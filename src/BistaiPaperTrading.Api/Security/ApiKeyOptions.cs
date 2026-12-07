namespace BistaiPaperTrading.Api.Security;

public sealed class ApiKeySecurityOptions
{
    public const string SectionName = "Security";
    public List<ApiKeyEntry> ApiKeys { get; set; } = [];
}

public sealed class ApiKeyEntry
{
    public string Key { get; set; } = string.Empty;
    public string OwnerId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
}

public sealed class RateLimitingSettings
{
    public const string SectionName = "RateLimiting";
    public bool Enabled { get; set; } = true;
    public int PermitLimit { get; set; } = 60;
    public int OrderPermitLimit { get; set; } = 30;
    public int WindowSeconds { get; set; } = 60;
}
