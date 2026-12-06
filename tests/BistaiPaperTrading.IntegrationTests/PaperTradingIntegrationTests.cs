using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BistaiPaperTrading.Application.DTOs;
using BistaiPaperTrading.Domain.Enums;
using BistaiPaperTrading.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BistaiPaperTrading.IntegrationTests;

public sealed class PaperTradingIntegrationTests(IntegrationTestWebAppFactory factory)
    : IClassFixture<IntegrationTestWebAppFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    private async Task<AccountResponse> CreateAccountAsync(decimal initialBalance, string owner = "BIST Trader")
    {
        var response = await _client.PostAsJsonAsync("/api/accounts", new CreateAccountRequest(owner, initialBalance));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<AccountResponse>())!;
    }

    [Fact]
    public async Task BuyAndSell_ShouldCreateBalancedLedgerEntries_AndUpdateCashAndPositions()
    {
        var account = await CreateAccountAsync(10_000m);

        // Buy 10 THYAO @ 250.50 TRY = 2,505.00 TRY
        var buyReq = new HttpRequestMessage(HttpMethod.Post, "/api/orders/buy")
        {
            Content = JsonContent.Create(new BuyOrderRequest(account.Id, "THYAO", 10m, 250.50m))
        };
        buyReq.Headers.Add("Idempotency-Key", $"buy-{Guid.NewGuid()}");
        var buyResp = await _client.SendAsync(buyReq);
        Assert.Equal(HttpStatusCode.OK, buyResp.StatusCode);

        var buyBody = (await buyResp.Content.ReadFromJsonAsync<OrderResponse>())!;
        Assert.Equal(2_505m, buyBody.TotalAmount);
        Assert.Equal(7_495m, buyBody.NewCashBalance);
        Assert.Equal(10m, buyBody.NewPositionQuantity);

        // Sell 4 THYAO @ 260.00 TRY = 1,040.00 TRY
        var sellReq = new HttpRequestMessage(HttpMethod.Post, "/api/orders/sell")
        {
            Content = JsonContent.Create(new SellOrderRequest(account.Id, "THYAO", 4m, 260.00m))
        };
        sellReq.Headers.Add("Idempotency-Key", $"sell-{Guid.NewGuid()}");
        var sellResp = await _client.SendAsync(sellReq);
        Assert.Equal(HttpStatusCode.OK, sellResp.StatusCode);

        var sellBody = (await sellResp.Content.ReadFromJsonAsync<OrderResponse>())!;
        Assert.Equal(1_040m, sellBody.TotalAmount);
        Assert.Equal(8_535m, sellBody.NewCashBalance);
        Assert.Equal(6m, sellBody.NewPositionQuantity);

        // Verify GET account
        var getAccount = await _client.GetFromJsonAsync<AccountResponse>($"/api/accounts/{account.Id}");
        Assert.NotNull(getAccount);
        Assert.Equal(8_535m, getAccount!.CashBalance);
        var position = Assert.Single(getAccount.Positions);
        Assert.Equal("THYAO", position.Symbol);
        Assert.Equal(6m, position.Quantity);
        Assert.Equal(250.50m, position.AverageCost);

        // Verify GET ledger: 3 transactions (Initial Deposit, Buy, Sell), every transaction balanced (Debits == Credits)
        var ledger = await _client.GetFromJsonAsync<List<LedgerTransactionDto>>($"/api/accounts/{account.Id}/ledger");
        Assert.NotNull(ledger);
        Assert.Equal(3, ledger!.Count);

        foreach (var tx in ledger)
        {
            var debits = tx.Entries.Where(e => e.Direction == nameof(EntryDirection.Debit)).Sum(e => e.Amount);
            var credits = tx.Entries.Where(e => e.Direction == nameof(EntryDirection.Credit)).Sum(e => e.Amount);
            Assert.Equal(debits, credits);
            Assert.Equal(tx.TotalAmount, debits);
        }
    }

    [Fact]
    public async Task Buy_WithInsufficientFunds_ShouldReturn422_AndRollbackAllWrites()
    {
        var account = await CreateAccountAsync(500m);

        var buyReq = new HttpRequestMessage(HttpMethod.Post, "/api/orders/buy")
        {
            Content = JsonContent.Create(new BuyOrderRequest(account.Id, "ASELS", 10m, 100m))
        };
        buyReq.Headers.Add("Idempotency-Key", $"buy-fail-{Guid.NewGuid()}");
        var buyResp = await _client.SendAsync(buyReq);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, buyResp.StatusCode);

        // Verify no partial ledger, position, or idempotency record was persisted
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var refreshed = await db.TradingAccounts.AsNoTracking().FirstAsync(a => a.Id == account.Id);
        Assert.Equal(500m, refreshed.CashBalance);

        var positionsCount = await db.Positions.AsNoTracking().CountAsync(p => p.AccountId == account.Id);
        Assert.Equal(0, positionsCount);

        var txCount = await db.LedgerTransactions.AsNoTracking().CountAsync(t => t.PrimaryAccountId == account.Id);
        Assert.Equal(1, txCount); // Only the initial deposit

        var idemCount = await db.IdempotencyRecords.AsNoTracking().CountAsync(r => r.AccountId == account.Id);
        Assert.Equal(0, idemCount);
    }

    [Fact]
    public async Task Sell_WithInsufficientShares_ShouldReturn422_AndLeaveStateUntouched()
    {
        var account = await CreateAccountAsync(5_000m);

        var buyReq = new HttpRequestMessage(HttpMethod.Post, "/api/orders/buy")
        {
            Content = JsonContent.Create(new BuyOrderRequest(account.Id, "THYAO", 5m, 200m))
        };
        buyReq.Headers.Add("Idempotency-Key", $"buy-init-{Guid.NewGuid()}");
        var buyResp = await _client.SendAsync(buyReq);
        Assert.Equal(HttpStatusCode.OK, buyResp.StatusCode);

        var sellReq = new HttpRequestMessage(HttpMethod.Post, "/api/orders/sell")
        {
            Content = JsonContent.Create(new SellOrderRequest(account.Id, "THYAO", 8m, 210m))
        };
        sellReq.Headers.Add("Idempotency-Key", $"sell-fail-{Guid.NewGuid()}");
        var sellResp = await _client.SendAsync(sellReq);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, sellResp.StatusCode);

        var getAccount = await _client.GetFromJsonAsync<AccountResponse>($"/api/accounts/{account.Id}");
        Assert.Equal(4_000m, getAccount!.CashBalance);
        var pos = Assert.Single(getAccount.Positions);
        Assert.Equal(5m, pos.Quantity);
    }

    [Fact]
    public async Task ConcurrentBuyOrders_CompetingForSameBalance_ShouldAllowOnlyOne_AndNeverGoNegative()
    {
        var account = await CreateAccountAsync(1_000m);

        // Two simultaneous 800 TRY buy orders competing for 1,000 TRY balance
        var key1 = $"conc-1-{Guid.NewGuid()}";
        var key2 = $"conc-2-{Guid.NewGuid()}";

        var task1 = SendBuyAsync(account.Id, "THYAO", 4m, 200m, key1);
        var task2 = SendBuyAsync(account.Id, "ASELS", 8m, 100m, key2);

        var responses = await Task.WhenAll(task1, task2);

        var successCount = responses.Count(r => r.StatusCode == HttpStatusCode.OK);
        var rejectedCount = responses.Count(r => r.StatusCode == HttpStatusCode.UnprocessableEntity);

        Assert.Equal(1, successCount);
        Assert.Equal(1, rejectedCount);

        var getAccount = await _client.GetFromJsonAsync<AccountResponse>($"/api/accounts/{account.Id}");
        Assert.NotNull(getAccount);
        Assert.Equal(200m, getAccount!.CashBalance);
        Assert.True(getAccount.CashBalance >= 0m);
        Assert.Single(getAccount.Positions);
    }

    [Fact]
    public async Task Idempotency_ExactRetry_ShouldReturnSameResponse_WithoutDuplicateLedgerEntries()
    {
        var account = await CreateAccountAsync(1_000m);
        var idemKey = $"deposit-retry-{Guid.NewGuid()}";
        var payload = new DepositRequest(500m, "Top-up");

        var req1 = new HttpRequestMessage(HttpMethod.Post, $"/api/accounts/{account.Id}/deposit")
        {
            Content = JsonContent.Create(payload)
        };
        req1.Headers.Add("Idempotency-Key", idemKey);
        var resp1 = await _client.SendAsync(req1);
        Assert.Equal(HttpStatusCode.OK, resp1.StatusCode);
        var body1 = (await resp1.Content.ReadFromJsonAsync<DepositResponse>())!;

        var req2 = new HttpRequestMessage(HttpMethod.Post, $"/api/accounts/{account.Id}/deposit")
        {
            Content = JsonContent.Create(payload)
        };
        req2.Headers.Add("Idempotency-Key", idemKey);
        var resp2 = await _client.SendAsync(req2);
        Assert.Equal(HttpStatusCode.OK, resp2.StatusCode);
        var body2 = (await resp2.Content.ReadFromJsonAsync<DepositResponse>())!;

        Assert.Equal(body1.TransactionId, body2.TransactionId);
        Assert.Equal(body1.NewCashBalance, body2.NewCashBalance);

        var getAccount = await _client.GetFromJsonAsync<AccountResponse>($"/api/accounts/{account.Id}");
        Assert.Equal(1_500m, getAccount!.CashBalance);

        var ledger = await _client.GetFromJsonAsync<List<LedgerTransactionDto>>($"/api/accounts/{account.Id}/ledger");
        Assert.Equal(2, ledger!.Count); // Initial deposit + 1 idempotent top-up
    }

    [Fact]
    public async Task Idempotency_SameKeyWithDifferentPayload_ShouldReturn409Conflict()
    {
        var account = await CreateAccountAsync(5_000m);
        var idemKey = $"buy-conflict-{Guid.NewGuid()}";

        var firstResp = await SendBuyAsync(account.Id, "THYAO", 5m, 100m, idemKey);
        Assert.Equal(HttpStatusCode.OK, firstResp.StatusCode);

        // Reuse the same Idempotency-Key with different quantity
        var conflictResp = await SendBuyAsync(account.Id, "THYAO", 10m, 100m, idemKey);
        Assert.Equal(HttpStatusCode.Conflict, conflictResp.StatusCode);
    }

    [Fact]
    public async Task Health_LivenessEndpoint_ShouldReturn200Healthy()
    {
        var response = await _client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Healthy", json.RootElement.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Health_ReadinessEndpoint_ShouldReturn200Healthy_WhenPostgresReachable()
    {
        var response = await _client.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Healthy", json.RootElement.GetProperty("status").GetString());

        var checks = json.RootElement.GetProperty("checks").EnumerateArray().ToList();
        var pgCheck = Assert.Single(checks, c => c.GetProperty("name").GetString() == "postgresql");
        Assert.Equal("Healthy", pgCheck.GetProperty("status").GetString());
    }

    private Task<HttpResponseMessage> SendBuyAsync(
        Guid accountId,
        string symbol,
        decimal quantity,
        decimal pricePerShare,
        string idempotencyKey)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/orders/buy")
        {
            Content = JsonContent.Create(new BuyOrderRequest(accountId, symbol, quantity, pricePerShare))
        };
        req.Headers.Add("Idempotency-Key", idempotencyKey);
        return _client.SendAsync(req);
    }
}
