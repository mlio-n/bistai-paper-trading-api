using BistaiPaperTrading.Application.Common;
using BistaiPaperTrading.Application.DTOs;
using BistaiPaperTrading.Domain.Constants;
using BistaiPaperTrading.Domain.Entities;
using BistaiPaperTrading.Domain.Enums;
using BistaiPaperTrading.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BistaiPaperTrading.Application.Services;

public sealed class TradingService(
    IAppDbContext db,
    IdempotencyExecutor idempotency,
    ILogger<TradingService> logger)
{
    public async Task<OrderResponse> BuyAsync(
        BuyOrderRequest request,
        string ownerId,
        string? idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        var symbol = NormalizeSymbol(request.Symbol);
        var quantity = decimal.Round(request.Quantity, 4, MidpointRounding.AwayFromZero);
        var pricePerShare = decimal.Round(request.PricePerShare, 4, MidpointRounding.AwayFromZero);
        var totalAmount = decimal.Round(quantity * pricePerShare, 4, MidpointRounding.AwayFromZero);

        if (quantity <= 0 || pricePerShare <= 0 || totalAmount <= 0)
        {
            throw new DomainValidationException("Order quantity, price, and total amount must be greater than zero.");
        }

        await EnsureOwnershipAsync(request.AccountId, ownerId, cancellationToken);

        return await idempotency.ExecuteAsync(
            request.AccountId,
            operation: "BUY",
            idempotencyKey,
            request,
            async now =>
            {
                // Atomic conditional debit: fails with 0 rows if cash_balance < totalAmount or account does not exist.
                var debitedRows = await db.TryDebitCashAsync(request.AccountId, totalAmount, now, cancellationToken);
                if (debitedRows == 0)
                {
                    var account = await db.TradingAccounts
                        .AsNoTracking()
                        .Where(a => a.Id == request.AccountId && a.AccountType == AccountType.User)
                        .Select(a => new { a.CashBalance })
                        .FirstOrDefaultAsync(cancellationToken);

                    if (account is null)
                    {
                        throw new AccountNotFoundException(request.AccountId);
                    }

                    throw new InsufficientFundsException(request.AccountId, totalAmount, account.CashBalance);
                }

                await db.AdjustCashUncheckedAsync(
                    SystemConstants.SystemClearingAccountId,
                    totalAmount,
                    now,
                    cancellationToken);

                await db.UpsertPositionBuyAsync(
                    request.AccountId,
                    symbol,
                    quantity,
                    pricePerShare,
                    now,
                    cancellationToken);

                var ledgerTx = LedgerTransaction.CreateBalanced(
                    primaryAccountId: request.AccountId,
                    type: TransactionType.Buy,
                    totalAmount: totalAmount,
                    description: $"BUY {quantity:0.####} {symbol} @ {pricePerShare:0.####} TRY",
                    debitAccountId: request.AccountId,
                    creditAccountId: SystemConstants.SystemClearingAccountId,
                    symbol: symbol,
                    quantity: quantity,
                    pricePerShare: pricePerShare,
                    idempotencyKey: idempotencyKey!.Trim(),
                    createdAt: now);

                db.LedgerTransactions.Add(ledgerTx);

                var newCashBalance = await db.TradingAccounts
                    .Where(a => a.Id == request.AccountId)
                    .Select(a => a.CashBalance)
                    .FirstAsync(cancellationToken);

                var newPositionQty = await db.Positions
                    .Where(p => p.AccountId == request.AccountId && p.Symbol == symbol)
                    .Select(p => p.Quantity)
                    .FirstAsync(cancellationToken);

                logger.LogInformation(
                    "Executed BUY order {TransactionId} for AccountId {AccountId}: {Quantity} {Symbol} @ {PricePerShare} TRY (Total: {TotalAmount})",
                    ledgerTx.Id, request.AccountId, quantity, symbol, pricePerShare, totalAmount);

                return new OrderResponse(
                    ledgerTx.Id,
                    request.AccountId,
                    "BUY",
                    symbol,
                    quantity,
                    pricePerShare,
                    totalAmount,
                    SystemConstants.Currency,
                    newCashBalance,
                    newPositionQty,
                    RealizedPnl: null,
                    now);
            },
            cancellationToken);
    }

    public async Task<OrderResponse> SellAsync(
        SellOrderRequest request,
        string ownerId,
        string? idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        var symbol = NormalizeSymbol(request.Symbol);
        var quantity = decimal.Round(request.Quantity, 4, MidpointRounding.AwayFromZero);
        var pricePerShare = decimal.Round(request.PricePerShare, 4, MidpointRounding.AwayFromZero);
        var totalAmount = decimal.Round(quantity * pricePerShare, 4, MidpointRounding.AwayFromZero);

        if (quantity <= 0 || pricePerShare <= 0 || totalAmount <= 0)
        {
            throw new DomainValidationException("Order quantity, price, and total amount must be greater than zero.");
        }

        await EnsureOwnershipAsync(request.AccountId, ownerId, cancellationToken);

        return await idempotency.ExecuteAsync(
            request.AccountId,
            operation: "SELL",
            idempotencyKey,
            request,
            async now =>
            {
                // Atomic conditional share debit + realized P&L calculation: returns null if quantity < requested quantity.
                var realizedPnl = await db.TryDebitPositionAndRecordPnlAsync(
                    request.AccountId,
                    symbol,
                    quantity,
                    pricePerShare,
                    now,
                    cancellationToken);

                if (!realizedPnl.HasValue)
                {
                    var availableQty = await db.Positions
                        .AsNoTracking()
                        .Where(p => p.AccountId == request.AccountId && p.Symbol == symbol)
                        .Select(p => (decimal?)p.Quantity)
                        .FirstOrDefaultAsync(cancellationToken) ?? 0m;

                    throw new InsufficientSharesException(request.AccountId, symbol, quantity, availableQty);
                }

                await db.AdjustCashUncheckedAsync(request.AccountId, totalAmount, now, cancellationToken);
                await db.AdjustCashUncheckedAsync(
                    SystemConstants.SystemClearingAccountId,
                    -totalAmount,
                    now,
                    cancellationToken);

                var ledgerTx = LedgerTransaction.CreateBalanced(
                    primaryAccountId: request.AccountId,
                    type: TransactionType.Sell,
                    totalAmount: totalAmount,
                    description: $"SELL {quantity:0.####} {symbol} @ {pricePerShare:0.####} TRY",
                    debitAccountId: SystemConstants.SystemClearingAccountId,
                    creditAccountId: request.AccountId,
                    symbol: symbol,
                    quantity: quantity,
                    pricePerShare: pricePerShare,
                    realizedPnl: realizedPnl.Value,
                    idempotencyKey: idempotencyKey!.Trim(),
                    createdAt: now);

                db.LedgerTransactions.Add(ledgerTx);

                var newCashBalance = await db.TradingAccounts
                    .Where(a => a.Id == request.AccountId)
                    .Select(a => a.CashBalance)
                    .FirstAsync(cancellationToken);

                var newPositionQty = await db.Positions
                    .Where(p => p.AccountId == request.AccountId && p.Symbol == symbol)
                    .Select(p => p.Quantity)
                    .FirstAsync(cancellationToken);

                logger.LogInformation(
                    "Executed SELL order {TransactionId} for AccountId {AccountId}: {Quantity} {Symbol} @ {PricePerShare} TRY (Total: {TotalAmount}, RealizedPnl: {RealizedPnl})",
                    ledgerTx.Id, request.AccountId, quantity, symbol, pricePerShare, totalAmount, realizedPnl.Value);

                return new OrderResponse(
                    ledgerTx.Id,
                    request.AccountId,
                    "SELL",
                    symbol,
                    quantity,
                    pricePerShare,
                    totalAmount,
                    SystemConstants.Currency,
                    newCashBalance,
                    newPositionQty,
                    realizedPnl.Value,
                    now);
            },
            cancellationToken);
    }

    private async Task EnsureOwnershipAsync(Guid accountId, string ownerId, CancellationToken cancellationToken)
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
}
