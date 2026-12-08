using BistaiPaperTrading.Domain.Enums;

namespace BistaiPaperTrading.Domain.Entities;

public sealed class LimitOrder
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public string Symbol { get; set; } = string.Empty;
    public OrderSide Side { get; set; }
    public decimal Quantity { get; set; }
    public decimal LimitPrice { get; set; }
    public LimitOrderStatus Status { get; set; } = LimitOrderStatus.Pending;
    public decimal? ExecutionPrice { get; set; }
    public Guid? FilledTransactionId { get; set; }
    public string? FailureReason { get; set; }
    public string? IdempotencyKey { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? FilledAt { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }

    /// <summary>
    /// PostgreSQL system column (xmin) mapped as an optimistic concurrency token.
    /// </summary>
    public uint RowVersion { get; set; }

    public TradingAccount Account { get; set; } = null!;
}
