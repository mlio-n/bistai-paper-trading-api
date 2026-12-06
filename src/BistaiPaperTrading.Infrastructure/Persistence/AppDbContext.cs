using BistaiPaperTrading.Application.Common;
using BistaiPaperTrading.Domain.Entities;
using BistaiPaperTrading.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace BistaiPaperTrading.Infrastructure.Persistence;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options), IAppDbContext
{
    public DbSet<TradingAccount> TradingAccounts => Set<TradingAccount>();
    public DbSet<Position> Positions => Set<Position>();
    public DbSet<LedgerTransaction> LedgerTransactions => Set<LedgerTransaction>();
    public DbSet<LedgerEntry> LedgerEntries => Set<LedgerEntry>();
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }

    public Task<int> TryDebitCashAsync(
        Guid accountId,
        decimal amount,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        return Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE trading_accounts
            SET cash_balance = cash_balance - {amount},
                updated_at = {now}
            WHERE id = {accountId}
              AND account_type = {(int)AccountType.User}
              AND cash_balance >= {amount}
            """, cancellationToken);
    }

    public Task<int> AdjustCashUncheckedAsync(
        Guid accountId,
        decimal delta,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        return Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE trading_accounts
            SET cash_balance = cash_balance + {delta},
                updated_at = {now}
            WHERE id = {accountId}
            """, cancellationToken);
    }

    public Task<int> TryDebitPositionAsync(
        Guid accountId,
        string symbol,
        decimal quantity,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        return Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE positions
            SET quantity = quantity - {quantity},
                updated_at = {now}
            WHERE account_id = {accountId}
              AND symbol = {symbol}
              AND quantity >= {quantity}
            """, cancellationToken);
    }

    public Task UpsertPositionBuyAsync(
        Guid accountId,
        string symbol,
        decimal quantity,
        decimal pricePerShare,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        var newId = Guid.NewGuid();
        return Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO positions (id, account_id, symbol, quantity, average_cost, updated_at)
            VALUES ({newId}, {accountId}, {symbol}, {quantity}, {pricePerShare}, {now})
            ON CONFLICT (account_id, symbol) DO UPDATE
            SET average_cost = ROUND(
                    ((positions.quantity * positions.average_cost) + (EXCLUDED.quantity * EXCLUDED.average_cost))
                    / (positions.quantity + EXCLUDED.quantity),
                    4
                ),
                quantity = positions.quantity + EXCLUDED.quantity,
                updated_at = EXCLUDED.updated_at
            """, cancellationToken);
    }
}
