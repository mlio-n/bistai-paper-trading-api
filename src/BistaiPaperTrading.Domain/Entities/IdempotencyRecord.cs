namespace BistaiPaperTrading.Domain.Entities;

public sealed class IdempotencyRecord
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public string Operation { get; set; } = string.Empty;
    public string Key { get; set; } = string.Empty;
    public string RequestHash { get; set; } = string.Empty;
    public int ResponseStatusCode { get; set; }
    public string ResponseBody { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
}
