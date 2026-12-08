using BistaiPaperTrading.Application.Common;
using BistaiPaperTrading.Application.DTOs;
using BistaiPaperTrading.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace BistaiPaperTrading.Api.Controllers;

[ApiController]
[Authorize]
[EnableRateLimiting("api")]
[Route("api/market")]
public sealed class MarketController(IMarketPriceProvider priceProvider) : ControllerBase
{
    /// <summary>
    /// Returns the latest simulated BIST share prices in TRY.
    /// </summary>
    [HttpGet("prices")]
    [ProducesResponseType(typeof(IReadOnlyList<MarketPriceResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<IReadOnlyList<MarketPriceResponse>>> GetPrices(CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var prices = await priceProvider.GetAllPricesAsync(cancellationToken);
        var response = prices
            .Select(kvp => new MarketPriceResponse(kvp.Key, kvp.Value, SystemConstants.Currency, now))
            .ToList();

        return Ok(response);
    }

    /// <summary>
    /// Updates the simulated market price for a BIST symbol (for demo and testing).
    /// </summary>
    [HttpPost("prices")]
    [ProducesResponseType(typeof(MarketPriceResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<MarketPriceResponse>> SetPrice(
        [FromBody] UpdateMarketPriceRequest request,
        CancellationToken cancellationToken)
    {
        var normalized = request.Symbol.Trim().ToUpperInvariant();
        await priceProvider.SetPriceAsync(normalized, request.Price, cancellationToken);
        var latest = await priceProvider.GetLatestPriceAsync(normalized, cancellationToken);

        return Ok(new MarketPriceResponse(
            normalized,
            latest ?? decimal.Round(request.Price, 4, MidpointRounding.AwayFromZero),
            SystemConstants.Currency,
            DateTimeOffset.UtcNow));
    }
}
