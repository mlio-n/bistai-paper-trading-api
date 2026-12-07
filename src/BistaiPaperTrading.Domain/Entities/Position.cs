namespace BistaiPaperTrading.Domain.Entities;

public sealed class Position
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public string Symbol { get; set; } = string.Empty;
    public decimal Quantity { get; set; }
    public decimal AverageCost { get; set; }
    public decimal RealizedPnl { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>
    /// PostgreSQL system column (xmin) mapped as an optimistic concurrency token.
    /// </summary>
    public uint RowVersion { get; set; }

    public TradingAccount Account { get; set; } = null!;
}
