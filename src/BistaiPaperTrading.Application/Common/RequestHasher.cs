using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace BistaiPaperTrading.Application.Common;

public static class RequestHasher
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    public static string ComputeHash<T>(T payload)
    {
        var json = JsonSerializer.Serialize(payload, SerializerOptions);
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(json));
        return Convert.ToHexStringLower(bytes);
    }

    public static string SerializeResponse<T>(T response)
        => JsonSerializer.Serialize(response, SerializerOptions);

    public static T DeserializeResponse<T>(string json)
        => JsonSerializer.Deserialize<T>(json, SerializerOptions)
           ?? throw new InvalidOperationException("Failed to deserialize stored idempotency response.");
}
