using BistaiPaperTrading.Domain.Constants;
using BistaiPaperTrading.Domain.Enums;

namespace BistaiPaperTrading.Domain.Entities;

public sealed class TradingAccount
{
    public Guid Id { get; set; }
    public string OwnerId { get; set; } = string.Empty;
    public string OwnerName { get; set; } = string.Empty;
    public AccountType AccountType { get; set; } = AccountType.User;
    public string Currency { get; set; } = SystemConstants.Currency;
    public decimal CashBalance { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>
    /// PostgreSQL system column (xmin) mapped as an optimistic concurrency token.
    /// </summary>
    public uint RowVersion { get; set; }

    public ICollection<Position> Positions { get; set; } = new List<Position>();
    public ICollection<LedgerEntry> LedgerEntries { get; set; } = new List<LedgerEntry>();
}
