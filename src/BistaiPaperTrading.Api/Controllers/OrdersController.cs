using BistaiPaperTrading.Application.DTOs;
using BistaiPaperTrading.Application.Services;
using Microsoft.AspNetCore.Mvc;

namespace BistaiPaperTrading.Api.Controllers;

[ApiController]
[Route("api/orders")]
public sealed class OrdersController(TradingService tradingService) : ControllerBase
{
    /// <summary>
    /// Executes a virtual BIST stock buy order in TRY (idempotent).
    /// </summary>
    [HttpPost("buy")]
    [ProducesResponseType(typeof(OrderResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<OrderResponse>> Buy(
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromBody] BuyOrderRequest request,
        CancellationToken cancellationToken)
    {
        var result = await tradingService.BuyAsync(request, idempotencyKey, cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// Executes a virtual BIST stock sell order in TRY (idempotent).
    /// </summary>
    [HttpPost("sell")]
    [ProducesResponseType(typeof(OrderResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<OrderResponse>> Sell(
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromBody] SellOrderRequest request,
        CancellationToken cancellationToken)
    {
        var result = await tradingService.SellAsync(request, idempotencyKey, cancellationToken);
        return Ok(result);
    }
}
