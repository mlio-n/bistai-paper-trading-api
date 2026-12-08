using System.ComponentModel.DataAnnotations;

namespace BistaiPaperTrading.Application.DTOs;

public sealed record CreateAccountRequest(
    [Required, StringLength(100, MinimumLength = 2)]
    string OwnerName,

    [Range(0, 1_000_000_000)]
    decimal InitialBalance
);

public sealed record DepositRequest(
    [Range(typeof(decimal), "0.0001", "1000000000", ParseLimitsInInvariantCulture = true)]
    decimal Amount,

    [StringLength(200)]
    string? Description
);

public sealed record BuyOrderRequest(
    [Required]
    Guid AccountId,

    [Required, StringLength(12, MinimumLength = 2), RegularExpression("^[A-Za-z0-9.]+$", ErrorMessage = "Symbol must be alphanumeric (e.g., THYAO, ASELS).")]
    string Symbol,

    [Range(typeof(decimal), "0.0001", "100000000", ParseLimitsInInvariantCulture = true)]
    decimal Quantity,

    [Range(typeof(decimal), "0.0001", "100000000", ParseLimitsInInvariantCulture = true)]
    decimal PricePerShare
);

public sealed record SellOrderRequest(
    [Required]
    Guid AccountId,

    [Required, StringLength(12, MinimumLength = 2), RegularExpression("^[A-Za-z0-9.]+$", ErrorMessage = "Symbol must be alphanumeric (e.g., THYAO, ASELS).")]
    string Symbol,

    [Range(typeof(decimal), "0.0001", "100000000", ParseLimitsInInvariantCulture = true)]
    decimal Quantity,

    [Range(typeof(decimal), "0.0001", "100000000", ParseLimitsInInvariantCulture = true)]
    decimal PricePerShare
);

public sealed class LedgerQueryParameters
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
    public string? Type { get; set; }
    public string? Symbol { get; set; }
    public DateTimeOffset? From { get; set; }
    public DateTimeOffset? To { get; set; }
}

public sealed record UpdateMarketPriceRequest(
    [Required, StringLength(12, MinimumLength = 2), RegularExpression("^[A-Za-z0-9.]+$", ErrorMessage = "Symbol must be alphanumeric (e.g., THYAO, ASELS).")]
    string Symbol,

    [Range(typeof(decimal), "0.0001", "100000000", ParseLimitsInInvariantCulture = true)]
    decimal Price
);

public sealed record CreateLimitOrderRequest(
    [Required]
    Guid AccountId,

    [Required, StringLength(12, MinimumLength = 2), RegularExpression("^[A-Za-z0-9.]+$", ErrorMessage = "Symbol must be alphanumeric (e.g., THYAO, ASELS).")]
    string Symbol,

    [Required, StringLength(10, MinimumLength = 3)]
    string Side,

    [Range(typeof(decimal), "0.0001", "100000000", ParseLimitsInInvariantCulture = true)]
    decimal Quantity,

    [Range(typeof(decimal), "0.0001", "100000000", ParseLimitsInInvariantCulture = true)]
    decimal LimitPrice
);
