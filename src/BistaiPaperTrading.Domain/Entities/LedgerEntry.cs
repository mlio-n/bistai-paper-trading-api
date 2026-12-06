using BistaiPaperTrading.Domain.Constants;
using BistaiPaperTrading.Domain.Enums;

namespace BistaiPaperTrading.Domain.Entities;

public sealed class LedgerEntry
{
    public Guid Id { get; set; }
    public Guid TransactionId { get; set; }
    public Guid AccountId { get; set; }
    public EntryDirection Direction { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = SystemConstants.Currency;
    public DateTimeOffset CreatedAt { get; set; }

    public LedgerTransaction Transaction { get; set; } = null!;
    public TradingAccount Account { get; set; } = null!;
}
