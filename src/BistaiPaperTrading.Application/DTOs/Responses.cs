namespace BistaiPaperTrading.Application.DTOs;

public sealed record AccountResponse(
    Guid Id,
    string OwnerName,
    string Currency,
    decimal CashBalance,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<PositionDto> Positions
);

public sealed record PositionDto(
    string Symbol,
    decimal Quantity,
    decimal AverageCost,
    decimal RealizedPnl,
    DateTimeOffset UpdatedAt
);

public sealed record DepositResponse(
    Guid TransactionId,
    Guid AccountId,
    decimal Amount,
    string Currency,
    decimal NewCashBalance,
    DateTimeOffset CreatedAt
);

public sealed record OrderResponse(
    Guid TransactionId,
    Guid AccountId,
    string Side,
    string Symbol,
    decimal Quantity,
    decimal PricePerShare,
    decimal TotalAmount,
    string Currency,
    decimal NewCashBalance,
    decimal NewPositionQuantity,
    decimal? RealizedPnl,
    DateTimeOffset ExecutedAt
);

public sealed record LedgerTransactionDto(
    Guid Id,
    string Type,
    string Currency,
    string? Symbol,
    decimal? Quantity,
    decimal? PricePerShare,
    decimal TotalAmount,
    decimal? RealizedPnl,
    string Description,
    string? IdempotencyKey,
    DateTimeOffset CreatedAt,
    IReadOnlyList<LedgerEntryDto> Entries
);

public sealed record LedgerEntryDto(
    Guid Id,
    Guid AccountId,
    string Direction,
    decimal Amount,
    string Currency,
    DateTimeOffset CreatedAt
);

public sealed record PagedResponse<T>(
    IReadOnlyList<T> Items,
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages,
    bool HasNextPage,
    bool HasPreviousPage
);

public sealed record PortfolioPositionDto(
    string Symbol,
    decimal Quantity,
    decimal AverageCost,
    decimal MarketPrice,
    string PriceSource,
    decimal CostBasis,
    decimal MarketValue,
    decimal UnrealizedPnl,
    decimal UnrealizedPnlPercent,
    decimal RealizedPnl
);

public sealed record PortfolioSummaryResponse(
    Guid AccountId,
    string OwnerName,
    string Currency,
    decimal CashBalance,
    decimal TotalInvestedCost,
    decimal TotalMarketValue,
    decimal TotalEquity,
    decimal TotalRealizedPnl,
    decimal TotalUnrealizedPnl,
    decimal TotalUnrealizedPnlPercent,
    IReadOnlyList<PortfolioPositionDto> Positions
);

public sealed record MarketPriceResponse(
    string Symbol,
    decimal Price,
    string Currency,
    DateTimeOffset UpdatedAt
);

public sealed record LimitOrderResponse(
    Guid Id,
    Guid AccountId,
    string Symbol,
    string Side,
    decimal Quantity,
    decimal LimitPrice,
    string Status,
    decimal? ExecutionPrice,
    Guid? FilledTransactionId,
    string? FailureReason,
    DateTimeOffset CreatedAt,
    DateTimeOffset? FilledAt,
    DateTimeOffset? CancelledAt
);

public sealed record LimitOrderMatchResultDto(
    Guid OrderId,
    Guid AccountId,
    string Symbol,
    string Side,
    decimal LimitPrice,
    decimal? MarketPrice,
    string Outcome,
    Guid? TransactionId,
    string? Detail
);

public sealed record MatchLimitOrdersResponse(
    int EvaluatedCount,
    int FilledCount,
    int SkippedCount,
    IReadOnlyList<LimitOrderMatchResultDto> Results
);
