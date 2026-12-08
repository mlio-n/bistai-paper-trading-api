using BistaiPaperTrading.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace BistaiPaperTrading.Application.Common;

public interface IAppDbContext
{
    DbSet<TradingAccount> TradingAccounts { get; }
    DbSet<Position> Positions { get; }
    DbSet<LedgerTransaction> LedgerTransactions { get; }
    DbSet<LedgerEntry> LedgerEntries { get; }
    DbSet<IdempotencyRecord> IdempotencyRecords { get; }
    DbSet<LimitOrder> LimitOrders { get; }
    DatabaseFacade Database { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically debits cash from a trading account only if cash_balance >= amount.
    /// </summary>
    Task<int> TryDebitCashAsync(Guid accountId, decimal amount, DateTimeOffset now, CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically credits or adjusts cash balance on an account (used for user credits and system clearing).
    /// </summary>
    Task<int> AdjustCashUncheckedAsync(Guid accountId, decimal delta, DateTimeOffset now, CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically debits share quantity from a position only if quantity >= requested quantity,
    /// accumulating realized P&amp;L and returning the realized P&amp;L for the sale (or null if insufficient shares).
    /// </summary>
    Task<decimal?> TryDebitPositionAndRecordPnlAsync(
        Guid accountId,
        string symbol,
        decimal quantity,
        decimal pricePerShare,
        DateTimeOffset now,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically inserts or updates a position on buy using PostgreSQL ON CONFLICT DO UPDATE.
    /// </summary>
    Task UpsertPositionBuyAsync(Guid accountId, string symbol, decimal quantity, decimal pricePerShare, DateTimeOffset now, CancellationToken cancellationToken = default);
}
