using BistaiPaperTrading.Application.Common;
using BistaiPaperTrading.Application.DTOs;
using BistaiPaperTrading.Domain.Entities;
using BistaiPaperTrading.Domain.Enums;
using BistaiPaperTrading.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BistaiPaperTrading.Application.Services;

public sealed class LimitOrderService(
    IAppDbContext db,
    IdempotencyExecutor idempotency,
    IMarketPriceProvider priceProvider,
    TradingService tradingService,
    ILogger<LimitOrderService> logger)
{
    public async Task<LimitOrderResponse> PlaceLimitOrderAsync(
        CreateLimitOrderRequest request,
        string ownerId,
        string? idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        if (!Enum.TryParse<OrderSide>(request.Side.Trim(), ignoreCase: true, out var side))
        {
            throw new DomainValidationException(
                $"Invalid order side '{request.Side}'. Allowed values: Buy, Sell.");
        }

        var symbol = NormalizeSymbol(request.Symbol);
        var quantity = decimal.Round(request.Quantity, 4, MidpointRounding.AwayFromZero);
        var limitPrice = decimal.Round(request.LimitPrice, 4, MidpointRounding.AwayFromZero);

        if (quantity <= 0m || limitPrice <= 0m)
        {
            throw new DomainValidationException("Order quantity and limit price must be greater than zero.");
        }

        await EnsureAccountOwnershipAsync(request.AccountId, ownerId, cancellationToken);

        return await idempotency.ExecuteAsync(
            request.AccountId,
            operation: "LIMIT_ORDER",
            idempotencyKey,
            request,
            async now =>
            {
                var order = new LimitOrder
                {
                    Id = Guid.NewGuid(),
                    AccountId = request.AccountId,
                    Symbol = symbol,
                    Side = side,
                    Quantity = quantity,
                    LimitPrice = limitPrice,
                    Status = LimitOrderStatus.Pending,
                    IdempotencyKey = idempotencyKey!.Trim(),
                    CreatedAt = now
                };

                db.LimitOrders.Add(order);

                logger.LogInformation(
                    "Created pending LimitOrder {OrderId} for AccountId {AccountId}: {Side} {Quantity} {Symbol} @ {LimitPrice} TRY",
                    order.Id, order.AccountId, order.Side, order.Quantity, order.Symbol, order.LimitPrice);

                return ToResponse(order);
            },
            cancellationToken);
    }

    public async Task<IReadOnlyList<LimitOrderResponse>> GetAccountLimitOrdersAsync(
        Guid accountId,
        string ownerId,
        string? statusFilter,
        CancellationToken cancellationToken = default)
    {
        await EnsureAccountOwnershipAsync(accountId, ownerId, cancellationToken);

        LimitOrderStatus? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(statusFilter))
        {
            if (!Enum.TryParse<LimitOrderStatus>(statusFilter.Trim(), ignoreCase: true, out var statusValue))
            {
                throw new DomainValidationException(
                    $"Invalid limit order status '{statusFilter}'. Allowed values: Pending, Filled, Cancelled.");
            }

            parsedStatus = statusValue;
        }

        var query = db.LimitOrders
            .AsNoTracking()
            .Where(o => o.AccountId == accountId);

        if (parsedStatus.HasValue)
        {
            query = query.Where(o => o.Status == parsedStatus.Value);
        }

        var orders = await query
            .OrderByDescending(o => o.CreatedAt)
            .ThenByDescending(o => o.Id)
            .ToListAsync(cancellationToken);

        return orders.Select(ToResponse).ToList();
    }

    public async Task<LimitOrderResponse> CancelLimitOrderAsync(
        Guid orderId,
        string ownerId,
        CancellationToken cancellationToken = default)
    {
        var order = await db.LimitOrders
            .Include(o => o.Account)
            .FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken)
            ?? throw new LimitOrderNotFoundException(orderId);

        if (!string.Equals(order.Account.OwnerId, ownerId, StringComparison.Ordinal))
        {
            throw new AccountAccessDeniedException(order.AccountId);
        }

        if (order.Status != LimitOrderStatus.Pending)
        {
            throw new InvalidOrderStateException(
                $"Limit order '{orderId}' cannot be cancelled because its status is '{order.Status}'.");
        }

        order.Status = LimitOrderStatus.Cancelled;
        order.CancelledAt = DateTimeOffset.UtcNow;

        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation(
            "Cancelled LimitOrder {OrderId} for AccountId {AccountId} ({Side} {Quantity} {Symbol})",
            order.Id, order.AccountId, order.Side, order.Quantity, order.Symbol);

        return ToResponse(order);
    }

    public async Task<MatchLimitOrdersResponse> MatchPendingOrdersAsync(
        string ownerId,
        Guid? accountId,
        string? symbol,
        CancellationToken cancellationToken = default)
    {
        if (accountId.HasValue)
        {
            await EnsureAccountOwnershipAsync(accountId.Value, ownerId, cancellationToken);
        }

        var query = db.LimitOrders
            .Include(o => o.Account)
            .Where(o => o.Status == LimitOrderStatus.Pending && o.Account.OwnerId == ownerId);

        if (accountId.HasValue)
        {
            query = query.Where(o => o.AccountId == accountId.Value);
        }

        if (!string.IsNullOrWhiteSpace(symbol))
        {
            var normalizedSymbol = NormalizeSymbol(symbol);
            query = query.Where(o => o.Symbol == normalizedSymbol);
        }

        var pendingOrders = await query
            .OrderBy(o => o.CreatedAt)
            .ThenBy(o => o.Id)
            .ToListAsync(cancellationToken);

        var results = new List<LimitOrderMatchResultDto>(pendingOrders.Count);
        var filledCount = 0;

        foreach (var order in pendingOrders)
        {
            var marketPrice = await priceProvider.GetLatestPriceAsync(order.Symbol, cancellationToken);
            if (!marketPrice.HasValue)
            {
                var detail = $"No market price available for '{order.Symbol}'.";
                order.FailureReason = detail;
                await db.SaveChangesAsync(cancellationToken);

                logger.LogWarning(
                    "LimitOrder {OrderId} for AccountId {AccountId} skipped: {Detail}",
                    order.Id, order.AccountId, detail);

                results.Add(new LimitOrderMatchResultDto(
                    order.Id, order.AccountId, order.Symbol, order.Side.ToString(),
                    order.LimitPrice, null, "NoMarketPrice", null, detail));
                continue;
            }

            var isTriggered = order.Side == OrderSide.Buy
                ? marketPrice.Value <= order.LimitPrice
                : marketPrice.Value >= order.LimitPrice;

            if (!isTriggered)
            {
                results.Add(new LimitOrderMatchResultDto(
                    order.Id, order.AccountId, order.Symbol, order.Side.ToString(),
                    order.LimitPrice, marketPrice.Value, "NotTriggered", null,
                    $"Market price {marketPrice.Value:0.####} did not meet {order.Side} limit {order.LimitPrice:0.####}."));
                continue;
            }

            try
            {
                var fillIdempotencyKey = $"limit-fill-{order.Id}";
                OrderResponse tx = order.Side == OrderSide.Buy
                    ? await tradingService.BuyAsync(
                        new BuyOrderRequest(order.AccountId, order.Symbol, order.Quantity, marketPrice.Value),
                        ownerId,
                        fillIdempotencyKey,
                        cancellationToken)
                    : await tradingService.SellAsync(
                        new SellOrderRequest(order.AccountId, order.Symbol, order.Quantity, marketPrice.Value),
                        ownerId,
                        fillIdempotencyKey,
                        cancellationToken);

                order.Status = LimitOrderStatus.Filled;
                order.ExecutionPrice = marketPrice.Value;
                order.FilledTransactionId = tx.TransactionId;
                order.FilledAt = tx.ExecutedAt;
                order.FailureReason = null;

                await db.SaveChangesAsync(cancellationToken);
                filledCount++;

                logger.LogInformation(
                    "Filled LimitOrder {OrderId} for AccountId {AccountId} via Transaction {TransactionId}: {Side} {Quantity} {Symbol} @ {ExecutionPrice} TRY",
                    order.Id, order.AccountId, tx.TransactionId, order.Side, order.Quantity, order.Symbol, marketPrice.Value);

                results.Add(new LimitOrderMatchResultDto(
                    order.Id, order.AccountId, order.Symbol, order.Side.ToString(),
                    order.LimitPrice, marketPrice.Value, "Filled", tx.TransactionId, null));
            }
            catch (DomainException ex) when (ex is InsufficientFundsException or InsufficientSharesException)
            {
                order.FailureReason = ex.Message;
                await db.SaveChangesAsync(cancellationToken);

                logger.LogWarning(
                    "LimitOrder {OrderId} for AccountId {AccountId} remained Pending: {Reason}",
                    order.Id, order.AccountId, ex.Message);

                results.Add(new LimitOrderMatchResultDto(
                    order.Id, order.AccountId, order.Symbol, order.Side.ToString(),
                    order.LimitPrice, marketPrice.Value, ex.GetType().Name, null, ex.Message));
            }
        }

        return new MatchLimitOrdersResponse(
            EvaluatedCount: pendingOrders.Count,
            FilledCount: filledCount,
            SkippedCount: pendingOrders.Count - filledCount,
            Results: results);
    }

    private async Task EnsureAccountOwnershipAsync(Guid accountId, string ownerId, CancellationToken cancellationToken)
    {
        var accountOwner = await db.TradingAccounts
            .AsNoTracking()
            .Where(a => a.Id == accountId && a.AccountType == AccountType.User)
            .Select(a => a.OwnerId)
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new AccountNotFoundException(accountId);

        if (!string.Equals(accountOwner, ownerId, StringComparison.Ordinal))
        {
            throw new AccountAccessDeniedException(accountId);
        }
    }

    private static string NormalizeSymbol(string symbol) => symbol.Trim().ToUpperInvariant();

    private static LimitOrderResponse ToResponse(LimitOrder order) => new(
        order.Id,
        order.AccountId,
        order.Symbol,
        order.Side.ToString(),
        order.Quantity,
        order.LimitPrice,
        order.Status.ToString(),
        order.ExecutionPrice,
        order.FilledTransactionId,
        order.FailureReason,
        order.CreatedAt,
        order.FilledAt,
        order.CancelledAt);
}
