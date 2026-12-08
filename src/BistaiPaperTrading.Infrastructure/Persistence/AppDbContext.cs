using System.Data;
using System.Data.Common;
using BistaiPaperTrading.Application.Common;
using BistaiPaperTrading.Domain.Entities;
using BistaiPaperTrading.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace BistaiPaperTrading.Infrastructure.Persistence;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options), IAppDbContext
{
    public DbSet<TradingAccount> TradingAccounts => Set<TradingAccount>();
    public DbSet<Position> Positions => Set<Position>();
    public DbSet<LedgerTransaction> LedgerTransactions => Set<LedgerTransaction>();
    public DbSet<LedgerEntry> LedgerEntries => Set<LedgerEntry>();
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();
    public DbSet<LimitOrder> LimitOrders => Set<LimitOrder>();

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

    public async Task<decimal?> TryDebitPositionAndRecordPnlAsync(
        Guid accountId,
        string symbol,
        decimal quantity,
        decimal pricePerShare,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        var connection = Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken);
        }

        await using var command = connection.CreateCommand();
        command.Transaction = Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = """
            UPDATE positions
            SET quantity = quantity - @quantity,
                realized_pnl = realized_pnl + ROUND((@price - average_cost) * @quantity, 4),
                updated_at = @now
            WHERE account_id = @accountId
              AND symbol = @symbol
              AND quantity >= @quantity
            RETURNING ROUND((@price - average_cost) * @quantity, 4)
            """;

        AddParam(command, "@accountId", accountId);
        AddParam(command, "@symbol", symbol);
        AddParam(command, "@quantity", quantity);
        AddParam(command, "@price", pricePerShare);
        AddParam(command, "@now", now);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (await reader.ReadAsync(cancellationToken))
        {
            return reader.GetDecimal(0);
        }

        return null;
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
            INSERT INTO positions (id, account_id, symbol, quantity, average_cost, realized_pnl, updated_at)
            VALUES ({newId}, {accountId}, {symbol}, {quantity}, {pricePerShare}, 0, {now})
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

    private static void AddParam(DbCommand command, string name, object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }
}
