using BistaiPaperTrading.Application.Common;
using BistaiPaperTrading.Application.DTOs;
using BistaiPaperTrading.Domain.Constants;
using BistaiPaperTrading.Domain.Entities;
using BistaiPaperTrading.Domain.Enums;
using BistaiPaperTrading.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace BistaiPaperTrading.Application.Services;

public sealed class TradingService(IAppDbContext db, IdempotencyExecutor idempotency)
{
    public async Task<OrderResponse> BuyAsync(
        BuyOrderRequest request,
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
                    now);
            },
            cancellationToken);
    }

    public async Task<OrderResponse> SellAsync(
        SellOrderRequest request,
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

        return await idempotency.ExecuteAsync(
            request.AccountId,
            operation: "SELL",
            idempotencyKey,
            request,
            async now =>
            {
                var accountExists = await db.TradingAccounts
                    .AsNoTracking()
                    .AnyAsync(a => a.Id == request.AccountId && a.AccountType == AccountType.User, cancellationToken);

                if (!accountExists)
                {
                    throw new AccountNotFoundException(request.AccountId);
                }

                // Atomic conditional share debit: fails with 0 rows if quantity < requested quantity.
                var debitedRows = await db.TryDebitPositionAsync(
                    request.AccountId,
                    symbol,
                    quantity,
                    now,
                    cancellationToken);

                if (debitedRows == 0)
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
                    now);
            },
            cancellationToken);
    }

    private static string NormalizeSymbol(string symbol) => symbol.Trim().ToUpperInvariant();
}
