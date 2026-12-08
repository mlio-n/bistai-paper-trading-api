using System.Collections.Concurrent;
using BistaiPaperTrading.Application.Common;
using BistaiPaperTrading.Domain.Exceptions;

namespace BistaiPaperTrading.Infrastructure.MarketData;

public sealed class SimulatedBistPriceProvider : IMarketPriceProvider
{
    private readonly ConcurrentDictionary<string, decimal> _prices = new(
        new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase)
        {
            ["THYAO"] = 285.5000m,
            ["ASELS"] = 72.4000m,
            ["TUPRS"] = 158.2000m,
            ["GARAN"] = 124.8000m,
            ["AKBNK"] = 61.3500m,
            ["EREGL"] = 49.8000m
        },
        StringComparer.OrdinalIgnoreCase);

    public Task<decimal?> GetLatestPriceAsync(string symbol, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(symbol))
        {
            return Task.FromResult<decimal?>(null);
        }

        var normalized = symbol.Trim().ToUpperInvariant();
        return Task.FromResult(_prices.TryGetValue(normalized, out var price) ? price : (decimal?)null);
    }

    public Task<IReadOnlyDictionary<string, decimal>> GetAllPricesAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyDictionary<string, decimal> snapshot = _prices
            .OrderBy(kvp => kvp.Key)
            .ToDictionary(kvp => kvp.Key, kvp => kvp.Value, StringComparer.OrdinalIgnoreCase);
        return Task.FromResult(snapshot);
    }

    public Task SetPriceAsync(string symbol, decimal price, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(symbol))
        {
            throw new DomainValidationException("Symbol is required.");
        }

        var roundedPrice = decimal.Round(price, 4, MidpointRounding.AwayFromZero);
        if (roundedPrice <= 0m)
        {
            throw new DomainValidationException("Market price must be greater than zero.");
        }

        var normalized = symbol.Trim().ToUpperInvariant();
        _prices[normalized] = roundedPrice;
        return Task.CompletedTask;
    }
}
