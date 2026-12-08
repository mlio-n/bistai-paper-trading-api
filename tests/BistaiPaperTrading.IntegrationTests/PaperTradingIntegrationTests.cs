using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BistaiPaperTrading.Application.DTOs;
using BistaiPaperTrading.Domain.Enums;
using BistaiPaperTrading.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BistaiPaperTrading.IntegrationTests;

public sealed class PaperTradingIntegrationTests(IntegrationTestWebAppFactory factory)
    : IClassFixture<IntegrationTestWebAppFactory>
{
    private readonly HttpClient _client = factory.CreateAuthenticatedClient();

    private async Task<AccountResponse> CreateAccountAsync(
        decimal initialBalance,
        string owner = "BIST Trader",
        HttpClient? client = null)
    {
        var httpClient = client ?? _client;
        var response = await httpClient.PostAsJsonAsync("/api/accounts", new CreateAccountRequest(owner, initialBalance));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<AccountResponse>())!;
    }

    [Fact]
    public async Task BuyAndSell_ShouldCreateBalancedLedgerEntries_AndUpdateCashAndPositions()
    {
        var account = await CreateAccountAsync(10_000m);

        // Buy 10 THYAO @ 250.50 TRY = 2,505.00 TRY
        var buyResp = await SendBuyAsync(account.Id, "THYAO", 10m, 250.50m, $"buy-{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.OK, buyResp.StatusCode);

        var buyBody = (await buyResp.Content.ReadFromJsonAsync<OrderResponse>())!;
        Assert.Equal(2_505m, buyBody.TotalAmount);
        Assert.Equal(7_495m, buyBody.NewCashBalance);
        Assert.Equal(10m, buyBody.NewPositionQuantity);
        Assert.Null(buyBody.RealizedPnl);

        // Sell 4 THYAO @ 260.00 TRY = 1,040.00 TRY -> Realized P&L = (260.00 - 250.50) * 4 = 38.00 TRY
        var sellResp = await SendSellAsync(account.Id, "THYAO", 4m, 260.00m, $"sell-{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.OK, sellResp.StatusCode);

        var sellBody = (await sellResp.Content.ReadFromJsonAsync<OrderResponse>())!;
        Assert.Equal(1_040m, sellBody.TotalAmount);
        Assert.Equal(8_535m, sellBody.NewCashBalance);
        Assert.Equal(6m, sellBody.NewPositionQuantity);
        Assert.Equal(38m, sellBody.RealizedPnl);

        // Verify GET account
        var getAccount = await _client.GetFromJsonAsync<AccountResponse>($"/api/accounts/{account.Id}");
        Assert.NotNull(getAccount);
        Assert.Equal(8_535m, getAccount!.CashBalance);
        var position = Assert.Single(getAccount.Positions);
        Assert.Equal("THYAO", position.Symbol);
        Assert.Equal(6m, position.Quantity);
        Assert.Equal(250.50m, position.AverageCost);
        Assert.Equal(38m, position.RealizedPnl);

        // Verify GET ledger: 3 transactions (Initial Deposit, Buy, Sell), every transaction balanced (Debits == Credits)
        var ledger = await _client.GetFromJsonAsync<PagedResponse<LedgerTransactionDto>>($"/api/accounts/{account.Id}/ledger");
        Assert.NotNull(ledger);
        Assert.Equal(3, ledger!.TotalCount);
        Assert.Equal(3, ledger.Items.Count);

        foreach (var tx in ledger.Items)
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

        var buyResp = await SendBuyAsync(account.Id, "ASELS", 10m, 100m, $"buy-fail-{Guid.NewGuid()}");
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

        var buyResp = await SendBuyAsync(account.Id, "THYAO", 5m, 200m, $"buy-init-{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.OK, buyResp.StatusCode);

        var sellResp = await SendSellAsync(account.Id, "THYAO", 8m, 210m, $"sell-fail-{Guid.NewGuid()}");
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

        var ledger = await _client.GetFromJsonAsync<PagedResponse<LedgerTransactionDto>>($"/api/accounts/{account.Id}/ledger");
        Assert.Equal(2, ledger!.TotalCount); // Initial deposit + 1 idempotent top-up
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
    public async Task PortfolioSummary_ShouldCalculateRealizedAndUnrealizedPnl_Accurately()
    {
        var account = await CreateAccountAsync(20_000m);

        // Buy 10 THYAO @ 200 = 2,000, then 10 THYAO @ 240 = 2,400 -> AvgCost = 220, Qty = 20
        Assert.Equal(HttpStatusCode.OK, (await SendBuyAsync(account.Id, "THYAO", 10m, 200m, $"b1-{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SendBuyAsync(account.Id, "THYAO", 10m, 240m, $"b2-{Guid.NewGuid()}")).StatusCode);

        // Sell 5 THYAO @ 260 -> Realized P&L = (260 - 220) * 5 = +200. Remaining Qty = 15, AvgCost = 220
        Assert.Equal(HttpStatusCode.OK, (await SendSellAsync(account.Id, "THYAO", 5m, 260m, $"s1-{Guid.NewGuid()}")).StatusCode);

        // Buy & fully close 10 ASELS (buy @ 100, sell @ 90 -> Realized P&L = -100, open qty = 0)
        Assert.Equal(HttpStatusCode.OK, (await SendBuyAsync(account.Id, "ASELS", 10m, 100m, $"b3-{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SendSellAsync(account.Id, "ASELS", 10m, 90m, $"s2-{Guid.NewGuid()}")).StatusCode);

        // Mark-to-market THYAO at 250 -> Unrealized P&L = (250 - 220) * 15 = +450
        var portfolio = await _client.GetFromJsonAsync<PortfolioSummaryResponse>(
            $"/api/accounts/{account.Id}/portfolio?prices=THYAO:250");

        Assert.NotNull(portfolio);
        // Cash = 20,000 - 2,000 - 2,400 + 1,300 - 1,000 + 900 = 16,800
        Assert.Equal(16_800m, portfolio!.CashBalance);
        Assert.Equal(3_300m, portfolio.TotalInvestedCost); // 15 * 220
        Assert.Equal(3_750m, portfolio.TotalMarketValue);  // 15 * 250
        Assert.Equal(20_550m, portfolio.TotalEquity);      // 16,800 + 3,750
        Assert.Equal(100m, portfolio.TotalRealizedPnl);    // +200 (THYAO) - 100 (ASELS)
        Assert.Equal(450m, portfolio.TotalUnrealizedPnl);
        Assert.Equal(13.6364m, portfolio.TotalUnrealizedPnlPercent);

        var openThyao = Assert.Single(portfolio.Positions);
        Assert.Equal("THYAO", openThyao.Symbol);
        Assert.Equal("Provided", openThyao.PriceSource);
        Assert.Equal(200m, openThyao.RealizedPnl);
        Assert.Equal(450m, openThyao.UnrealizedPnl);
    }

    [Fact]
    public async Task Ledger_ShouldSupportPaginationAndFiltering_ByTypeAndSymbol()
    {
        var account = await CreateAccountAsync(15_000m);

        Assert.Equal(HttpStatusCode.OK, (await SendBuyAsync(account.Id, "THYAO", 10m, 200m, $"lb1-{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SendBuyAsync(account.Id, "ASELS", 10m, 100m, $"lb2-{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SendSellAsync(account.Id, "THYAO", 4m, 220m, $"ls1-{Guid.NewGuid()}")).StatusCode);

        // Total = 4 (Initial Deposit + 2 Buys + 1 Sell). Page 1 size 2 -> 2 items, HasNextPage = true
        var page1 = await _client.GetFromJsonAsync<PagedResponse<LedgerTransactionDto>>(
            $"/api/accounts/{account.Id}/ledger?page=1&pageSize=2");
        Assert.NotNull(page1);
        Assert.Equal(4, page1!.TotalCount);
        Assert.Equal(2, page1.TotalPages);
        Assert.Equal(2, page1.Items.Count);
        Assert.True(page1.HasNextPage);
        Assert.False(page1.HasPreviousPage);

        // Filter by symbol=THYAO -> 2 transactions (1 Buy, 1 Sell)
        var thyaoOnly = await _client.GetFromJsonAsync<PagedResponse<LedgerTransactionDto>>(
            $"/api/accounts/{account.Id}/ledger?symbol=thyao");
        Assert.Equal(2, thyaoOnly!.TotalCount);
        Assert.All(thyaoOnly.Items, item => Assert.Equal("THYAO", item.Symbol));

        // Filter by type=Buy&symbol=ASELS -> 1 transaction
        var aselsBuy = await _client.GetFromJsonAsync<PagedResponse<LedgerTransactionDto>>(
            $"/api/accounts/{account.Id}/ledger?type=Buy&symbol=ASELS");
        var singleTx = Assert.Single(aselsBuy!.Items);
        Assert.Equal("Buy", singleTx.Type);
        Assert.Equal("ASELS", singleTx.Symbol);
    }

    [Fact]
    public async Task Auth_MissingOrInvalidApiKey_ShouldReturn401_WhileHealthEndpointsRemainPublic()
    {
        using var unauthClient = factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await unauthClient.GetAsync("/health")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await unauthClient.GetAsync("/health/ready")).StatusCode);

        var missingKeyResp = await unauthClient.PostAsJsonAsync(
            "/api/accounts",
            new CreateAccountRequest("Unauthorized User", 1_000m));
        Assert.Equal(HttpStatusCode.Unauthorized, missingKeyResp.StatusCode);

        using var badKeyClient = factory.CreateAuthenticatedClient("wrong-api-key");
        var invalidKeyResp = await badKeyClient.PostAsJsonAsync(
            "/api/accounts",
            new CreateAccountRequest("Unauthorized User", 1_000m));
        Assert.Equal(HttpStatusCode.Unauthorized, invalidKeyResp.StatusCode);
    }

    [Fact]
    public async Task OwnershipIsolation_AnotherOwnerAccessingAccount_ShouldReturn403Forbidden()
    {
        var trader1Account = await CreateAccountAsync(5_000m, "Trader One");
        using var trader2Client = factory.CreateAuthenticatedClient(IntegrationTestWebAppFactory.SecondaryApiKey);

        Assert.Equal(HttpStatusCode.Forbidden, (await trader2Client.GetAsync($"/api/accounts/{trader1Account.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await trader2Client.GetAsync($"/api/accounts/{trader1Account.Id}/portfolio")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await trader2Client.GetAsync($"/api/accounts/{trader1Account.Id}/ledger")).StatusCode);

        var depositReq = new HttpRequestMessage(HttpMethod.Post, $"/api/accounts/{trader1Account.Id}/deposit")
        {
            Content = JsonContent.Create(new DepositRequest(100m, "Intrusion"))
        };
        depositReq.Headers.Add("Idempotency-Key", $"forbid-dep-{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.Forbidden, (await trader2Client.SendAsync(depositReq)).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden,
            (await SendBuyAsync(trader1Account.Id, "THYAO", 1m, 100m, $"forbid-buy-{Guid.NewGuid()}", trader2Client)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await SendSellAsync(trader1Account.Id, "THYAO", 1m, 100m, $"forbid-sell-{Guid.NewGuid()}", trader2Client)).StatusCode);
    }

    [Fact]
    public async Task RateLimiting_WhenLimitExceeded_ShouldReturn429ProblemDetails()
    {
        using var limitedFactory = factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnection"] = factory.ConnectionString,
                    ["Database:AutoMigrate"] = "false",
                    ["RateLimiting:Enabled"] = "true",
                    ["RateLimiting:PermitLimit"] = "2",
                    ["RateLimiting:OrderPermitLimit"] = "2",
                    ["RateLimiting:WindowSeconds"] = "60"
                });
            });
        });

        using var limitedClient = limitedFactory.CreateClient();
        limitedClient.DefaultRequestHeaders.Add("X-Api-Key", IntegrationTestWebAppFactory.PrimaryApiKey);

        // Request 1 & 2 succeed (creating account + reading account)
        var account = await CreateAccountAsync(1_000m, "Rate Limited Trader", limitedClient);
        var secondResp = await limitedClient.GetAsync($"/api/accounts/{account.Id}");
        Assert.Equal(HttpStatusCode.OK, secondResp.StatusCode);

        // Request 3 within same window exceeds PermitLimit=2 -> 429 TooManyRequests
        var thirdResp = await limitedClient.GetAsync($"/api/accounts/{account.Id}");
        Assert.Equal(HttpStatusCode.TooManyRequests, thirdResp.StatusCode);

        using var json = JsonDocument.Parse(await thirdResp.Content.ReadAsStringAsync());
        Assert.Equal(429, json.RootElement.GetProperty("status").GetInt32());
        Assert.Equal("Too Many Requests", json.RootElement.GetProperty("title").GetString());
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

    [Fact]
    public async Task CorrelationId_ShouldEchoProvidedHeader_AndGenerateWhenMissing()
    {
        var customCorrelationId = $"bistai-corr-{Guid.NewGuid()}";
        var req = new HttpRequestMessage(HttpMethod.Get, "/health");
        req.Headers.Add("X-Correlation-Id", customCorrelationId);

        var echoedResp = await _client.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, echoedResp.StatusCode);
        Assert.True(echoedResp.Headers.TryGetValues("X-Correlation-Id", out var echoedValues));
        Assert.Equal(customCorrelationId, Assert.Single(echoedValues));

        // Missing header generates a GUID and propagates into ProblemDetails on errors
        var errResp = await _client.GetAsync($"/api/accounts/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, errResp.StatusCode);
        Assert.True(errResp.Headers.TryGetValues("X-Correlation-Id", out var generatedValues));
        var generatedId = Assert.Single(generatedValues);
        Assert.True(Guid.TryParse(generatedId, out _));

        using var json = JsonDocument.Parse(await errResp.Content.ReadAsStringAsync());
        Assert.Equal(generatedId, json.RootElement.GetProperty("correlationId").GetString());
    }

    [Fact]
    public async Task PortfolioSummary_WithoutPricesQuery_ShouldUseMarketPriceProvider_AndAllowOverride()
    {
        var account = await CreateAccountAsync(10_000m);
        var originalPrices = await _client.GetFromJsonAsync<List<MarketPriceResponse>>("/api/market/prices");
        var originalTuprs = originalPrices!.First(p => p.Symbol == "TUPRS").Price;

        try
        {
            // Buy 10 TUPRS @ 150.00 = 1,500.00 TRY
            Assert.Equal(HttpStatusCode.OK, (await SendBuyAsync(account.Id, "TUPRS", 10m, 150m, $"tuprs-buy-{Guid.NewGuid()}")).StatusCode);

            // Set market provider price to 175.00 -> Unrealized P&L = (175 - 150) * 10 = +250
            await SetMarketPriceAsync("TUPRS", 175m);

            var autoPortfolio = await _client.GetFromJsonAsync<PortfolioSummaryResponse>($"/api/accounts/{account.Id}/portfolio");
            Assert.NotNull(autoPortfolio);
            var autoPos = Assert.Single(autoPortfolio!.Positions);
            Assert.Equal("MarketProvider", autoPos.PriceSource);
            Assert.Equal(175m, autoPos.MarketPrice);
            Assert.Equal(250m, autoPortfolio.TotalUnrealizedPnl);

            // Explicit ?prices= query overrides IMarketPriceProvider
            var overridePortfolio = await _client.GetFromJsonAsync<PortfolioSummaryResponse>(
                $"/api/accounts/{account.Id}/portfolio?prices=TUPRS:180");
            var overridePos = Assert.Single(overridePortfolio!.Positions);
            Assert.Equal("Provided", overridePos.PriceSource);
            Assert.Equal(180m, overridePos.MarketPrice);
            Assert.Equal(300m, overridePortfolio.TotalUnrealizedPnl);
        }
        finally
        {
            await SetMarketPriceAsync("TUPRS", originalTuprs);
        }
    }

    [Fact]
    public async Task LimitOrder_Lifecycle_BuyAndSellMatch_ShouldExecuteThroughDoubleEntryLedger()
    {
        var account = await CreateAccountAsync(10_000m);
        var originalPrices = await _client.GetFromJsonAsync<List<MarketPriceResponse>>("/api/market/prices");
        var originalEregl = originalPrices!.First(p => p.Symbol == "EREGL").Price;

        try
        {
            await SetMarketPriceAsync("EREGL", 52m);

            // Place idempotent BUY limit order for 10 EREGL @ max 48.00 TRY
            var buyIdemKey = $"lim-buy-{Guid.NewGuid()}";
            var createBuyResp = await SendLimitOrderAsync(account.Id, "EREGL", "Buy", 10m, 48m, buyIdemKey);
            Assert.Equal(HttpStatusCode.Created, createBuyResp.StatusCode);
            var createdBuy = (await createBuyResp.Content.ReadFromJsonAsync<LimitOrderResponse>())!;
            Assert.Equal("Pending", createdBuy.Status);

            // Idempotent retry returns same LimitOrder Id
            var retryBuyResp = await SendLimitOrderAsync(account.Id, "EREGL", "Buy", 10m, 48m, buyIdemKey);
            Assert.Equal(HttpStatusCode.Created, retryBuyResp.StatusCode);
            var retriedBuy = (await retryBuyResp.Content.ReadFromJsonAsync<LimitOrderResponse>())!;
            Assert.Equal(createdBuy.Id, retriedBuy.Id);

            // At 52.00 (> 48.00), BUY limit order must NOT trigger
            var noMatchResp = await _client.PostAsync($"/api/orders/limit/match?accountId={account.Id}", null);
            Assert.Equal(HttpStatusCode.OK, noMatchResp.StatusCode);
            var noMatch = (await noMatchResp.Content.ReadFromJsonAsync<MatchLimitOrdersResponse>())!;
            Assert.Equal(0, noMatch.FilledCount);

            // Market drops to 47.50 <= 48.00 -> BUY fills @ 47.50 (475.00 TRY)
            await SetMarketPriceAsync("EREGL", 47.50m);
            var buyMatchResp = await _client.PostAsync($"/api/orders/limit/match?accountId={account.Id}", null);
            Assert.Equal(HttpStatusCode.OK, buyMatchResp.StatusCode);
            var buyMatch = (await buyMatchResp.Content.ReadFromJsonAsync<MatchLimitOrdersResponse>())!;
            Assert.Equal(1, buyMatch.FilledCount);
            var buyFill = Assert.Single(buyMatch.Results, r => r.OrderId == createdBuy.Id);
            Assert.Equal("Filled", buyFill.Outcome);
            Assert.NotNull(buyFill.TransactionId);

            // Place SELL limit order for 4 EREGL @ min 55.00 TRY
            var createSellResp = await SendLimitOrderAsync(account.Id, "EREGL", "Sell", 4m, 55m, $"lim-sell-{Guid.NewGuid()}");
            Assert.Equal(HttpStatusCode.Created, createSellResp.StatusCode);
            var createdSell = (await createSellResp.Content.ReadFromJsonAsync<LimitOrderResponse>())!;

            // Market rises to 56.00 >= 55.00 -> SELL fills @ 56.00 (224.00 TRY, RealizedPnl = (56.00 - 47.50) * 4 = 34.00)
            await SetMarketPriceAsync("EREGL", 56m);
            var sellMatchResp = await _client.PostAsync($"/api/orders/limit/match?accountId={account.Id}", null);
            Assert.Equal(HttpStatusCode.OK, sellMatchResp.StatusCode);
            var sellMatch = (await sellMatchResp.Content.ReadFromJsonAsync<MatchLimitOrdersResponse>())!;
            Assert.Equal(1, sellMatch.FilledCount);

            // Verify account cash (10,000 - 475 + 224 = 9,749), position (6 EREGL), and filled orders list
            var refreshed = await _client.GetFromJsonAsync<AccountResponse>($"/api/accounts/{account.Id}");
            Assert.Equal(9_749m, refreshed!.CashBalance);
            var pos = Assert.Single(refreshed.Positions);
            Assert.Equal(6m, pos.Quantity);
            Assert.Equal(34m, pos.RealizedPnl);

            var filledOrders = await _client.GetFromJsonAsync<List<LimitOrderResponse>>(
                $"/api/accounts/{account.Id}/orders/limit?status=Filled");
            Assert.Equal(2, filledOrders!.Count);
            Assert.Contains(filledOrders, o => o.Id == createdBuy.Id && o.ExecutionPrice == 47.50m);
            Assert.Contains(filledOrders, o => o.Id == createdSell.Id && o.ExecutionPrice == 56m);
        }
        finally
        {
            await SetMarketPriceAsync("EREGL", originalEregl);
        }
    }

    [Fact]
    public async Task LimitOrder_CancelPending_ShouldSucceed_AndRejectInvalidOrForeignCancel()
    {
        var account = await CreateAccountAsync(5_000m);
        var createResp = await SendLimitOrderAsync(account.Id, "AKBNK", "Buy", 10m, 55m, $"lim-cancel-{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var order = (await createResp.Content.ReadFromJsonAsync<LimitOrderResponse>())!;

        // Foreign owner cannot cancel -> 403 Forbidden
        using var trader2Client = factory.CreateAuthenticatedClient(IntegrationTestWebAppFactory.SecondaryApiKey);
        var foreignCancel = await trader2Client.DeleteAsync($"/api/orders/limit/{order.Id}");
        Assert.Equal(HttpStatusCode.Forbidden, foreignCancel.StatusCode);

        // Owner cancels -> 200 OK
        var cancelResp = await _client.DeleteAsync($"/api/orders/limit/{order.Id}");
        Assert.Equal(HttpStatusCode.OK, cancelResp.StatusCode);
        var cancelled = (await cancelResp.Content.ReadFromJsonAsync<LimitOrderResponse>())!;
        Assert.Equal("Cancelled", cancelled.Status);
        Assert.NotNull(cancelled.CancelledAt);

        // Re-cancelling an already cancelled order -> 409 Conflict
        var secondCancel = await _client.DeleteAsync($"/api/orders/limit/{order.Id}");
        Assert.Equal(HttpStatusCode.Conflict, secondCancel.StatusCode);
    }

    [Fact]
    public async Task LimitOrder_MatchWithInsufficientFunds_ShouldKeepOrderPending_AndRecordFailureReason()
    {
        var account = await CreateAccountAsync(500m);
        var originalPrices = await _client.GetFromJsonAsync<List<MarketPriceResponse>>("/api/market/prices");
        var originalGaran = originalPrices!.First(p => p.Symbol == "GARAN").Price;

        try
        {
            // Order requires 1,000 TRY at 100 TRY/share, but account only has 500 TRY
            var createResp = await SendLimitOrderAsync(account.Id, "GARAN", "Buy", 10m, 120m, $"lim-insuff-{Guid.NewGuid()}");
            Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
            var order = (await createResp.Content.ReadFromJsonAsync<LimitOrderResponse>())!;

            await SetMarketPriceAsync("GARAN", 100m);
            var matchResp = await _client.PostAsync($"/api/orders/limit/match?accountId={account.Id}", null);
            Assert.Equal(HttpStatusCode.OK, matchResp.StatusCode);
            var match = (await matchResp.Content.ReadFromJsonAsync<MatchLimitOrdersResponse>())!;
            Assert.Equal(0, match.FilledCount);
            Assert.Equal(1, match.SkippedCount);

            var orders = await _client.GetFromJsonAsync<List<LimitOrderResponse>>(
                $"/api/accounts/{account.Id}/orders/limit?status=Pending");
            var stillPending = Assert.Single(orders!);
            Assert.Equal(order.Id, stillPending.Id);
            Assert.Equal("Pending", stillPending.Status);
            Assert.Contains("Insufficient TRY balance", stillPending.FailureReason);
        }
        finally
        {
            await SetMarketPriceAsync("GARAN", originalGaran);
        }
    }

    private Task<HttpResponseMessage> SendLimitOrderAsync(
        Guid accountId,
        string symbol,
        string side,
        decimal quantity,
        decimal limitPrice,
        string idempotencyKey,
        HttpClient? client = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/orders/limit")
        {
            Content = JsonContent.Create(new CreateLimitOrderRequest(accountId, symbol, side, quantity, limitPrice))
        };
        req.Headers.Add("Idempotency-Key", idempotencyKey);
        return (client ?? _client).SendAsync(req);
    }

    private async Task SetMarketPriceAsync(string symbol, decimal price)
    {
        var resp = await _client.PostAsJsonAsync("/api/market/prices", new UpdateMarketPriceRequest(symbol, price));
        resp.EnsureSuccessStatusCode();
    }

    private Task<HttpResponseMessage> SendBuyAsync(
        Guid accountId,
        string symbol,
        decimal quantity,
        decimal pricePerShare,
        string idempotencyKey,
        HttpClient? client = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/orders/buy")
        {
            Content = JsonContent.Create(new BuyOrderRequest(accountId, symbol, quantity, pricePerShare))
        };
        req.Headers.Add("Idempotency-Key", idempotencyKey);
        return (client ?? _client).SendAsync(req);
    }

    private Task<HttpResponseMessage> SendSellAsync(
        Guid accountId,
        string symbol,
        decimal quantity,
        decimal pricePerShare,
        string idempotencyKey,
        HttpClient? client = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/orders/sell")
        {
            Content = JsonContent.Create(new SellOrderRequest(accountId, symbol, quantity, pricePerShare))
        };
        req.Headers.Add("Idempotency-Key", idempotencyKey);
        return (client ?? _client).SendAsync(req);
    }
}
