using System.Data;
using BistaiPaperTrading.Application.Common;
using BistaiPaperTrading.Application.DTOs;
using BistaiPaperTrading.Domain.Constants;
using BistaiPaperTrading.Domain.Entities;
using BistaiPaperTrading.Domain.Enums;
using BistaiPaperTrading.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace BistaiPaperTrading.Application.Services;

public sealed class AccountService(IAppDbContext db, IdempotencyExecutor idempotency)
{
    public async Task<AccountResponse> CreateAccountAsync(
        CreateAccountRequest request,
        CancellationToken cancellationToken = default)
    {
        var initialBalance = decimal.Round(request.InitialBalance, 4, MidpointRounding.AwayFromZero);
        if (initialBalance < 0)
        {
            throw new DomainValidationException("Initial balance cannot be negative.");
        }

        var now = DateTimeOffset.UtcNow;
        var account = new TradingAccount
        {
            Id = Guid.NewGuid(),
            OwnerName = request.OwnerName.Trim(),
            AccountType = AccountType.User,
            Currency = SystemConstants.Currency,
            CashBalance = initialBalance,
            CreatedAt = now,
            UpdatedAt = now
        };

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        try
        {
            db.TradingAccounts.Add(account);

            if (initialBalance > 0)
            {
                await db.AdjustCashUncheckedAsync(
                    SystemConstants.SystemClearingAccountId,
                    -initialBalance,
                    now,
                    cancellationToken);

                var ledgerTx = LedgerTransaction.CreateBalanced(
                    primaryAccountId: account.Id,
                    type: TransactionType.Deposit,
                    totalAmount: initialBalance,
                    description: "Initial virtual TRY deposit",
                    debitAccountId: SystemConstants.SystemClearingAccountId,
                    creditAccountId: account.Id,
                    createdAt: now);

                db.LedgerTransactions.Add(ledgerTx);
            }

            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }

        return new AccountResponse(
            account.Id,
            account.OwnerName,
            account.Currency,
            account.CashBalance,
            account.CreatedAt,
            account.UpdatedAt,
            Array.Empty<PositionDto>());
    }

    public async Task<DepositResponse> DepositAsync(
        Guid accountId,
        DepositRequest request,
        string? idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        var amount = decimal.Round(request.Amount, 4, MidpointRounding.AwayFromZero);
        if (amount <= 0)
        {
            throw new DomainValidationException("Deposit amount must be greater than zero.");
        }

        return await idempotency.ExecuteAsync(
            accountId,
            operation: "DEPOSIT",
            idempotencyKey,
            request,
            async now =>
            {
                var updatedRows = await db.AdjustCashUncheckedAsync(accountId, amount, now, cancellationToken);
                if (updatedRows == 0)
                {
                    throw new AccountNotFoundException(accountId);
                }

                await db.AdjustCashUncheckedAsync(
                    SystemConstants.SystemClearingAccountId,
                    -amount,
                    now,
                    cancellationToken);

                var ledgerTx = LedgerTransaction.CreateBalanced(
                    primaryAccountId: accountId,
                    type: TransactionType.Deposit,
                    totalAmount: amount,
                    description: string.IsNullOrWhiteSpace(request.Description)
                        ? "Virtual TRY deposit"
                        : request.Description.Trim(),
                    debitAccountId: SystemConstants.SystemClearingAccountId,
                    creditAccountId: accountId,
                    idempotencyKey: idempotencyKey!.Trim(),
                    createdAt: now);

                db.LedgerTransactions.Add(ledgerTx);

                var newBalance = await db.TradingAccounts
                    .Where(a => a.Id == accountId)
                    .Select(a => a.CashBalance)
                    .FirstAsync(cancellationToken);

                return new DepositResponse(
                    ledgerTx.Id,
                    accountId,
                    amount,
                    SystemConstants.Currency,
                    newBalance,
                    now);
            },
            cancellationToken);
    }

    public async Task<AccountResponse> GetAccountAsync(
        Guid accountId,
        CancellationToken cancellationToken = default)
    {
        var account = await db.TradingAccounts
            .AsNoTracking()
            .Include(a => a.Positions.Where(p => p.Quantity > 0))
            .FirstOrDefaultAsync(a => a.Id == accountId && a.AccountType == AccountType.User, cancellationToken);

        if (account is null)
        {
            throw new AccountNotFoundException(accountId);
        }

        var positions = account.Positions
            .OrderBy(p => p.Symbol)
            .Select(p => new PositionDto(p.Symbol, p.Quantity, p.AverageCost, p.UpdatedAt))
            .ToList();

        return new AccountResponse(
            account.Id,
            account.OwnerName,
            account.Currency,
            account.CashBalance,
            account.CreatedAt,
            account.UpdatedAt,
            positions);
    }

    public async Task<IReadOnlyList<LedgerTransactionDto>> GetLedgerAsync(
        Guid accountId,
        CancellationToken cancellationToken = default)
    {
        var exists = await db.TradingAccounts
            .AsNoTracking()
            .AnyAsync(a => a.Id == accountId && a.AccountType == AccountType.User, cancellationToken);

        if (!exists)
        {
            throw new AccountNotFoundException(accountId);
        }

        var transactions = await db.LedgerTransactions
            .AsNoTracking()
            .Where(t => t.PrimaryAccountId == accountId)
            .Include(t => t.Entries)
            .OrderByDescending(t => t.CreatedAt)
            .ToListAsync(cancellationToken);

        return transactions.Select(t => new LedgerTransactionDto(
            t.Id,
            t.Type.ToString(),
            t.Currency,
            t.Symbol,
            t.Quantity,
            t.PricePerShare,
            t.TotalAmount,
            t.Description,
            t.IdempotencyKey,
            t.CreatedAt,
            t.Entries
                .OrderBy(e => e.Direction)
                .Select(e => new LedgerEntryDto(
                    e.Id,
                    e.AccountId,
                    e.Direction.ToString(),
                    e.Amount,
                    e.Currency,
                    e.CreatedAt))
                .ToList()))
            .ToList();
    }
}
