namespace BistaiPaperTrading.Application.Common;

public interface IMarketPriceProvider
{
    Task<decimal?> GetLatestPriceAsync(string symbol, CancellationToken cancellationToken = default);
    Task<IReadOnlyDictionary<string, decimal>> GetAllPricesAsync(CancellationToken cancellationToken = default);
    Task SetPriceAsync(string symbol, decimal price, CancellationToken cancellationToken = default);
}
