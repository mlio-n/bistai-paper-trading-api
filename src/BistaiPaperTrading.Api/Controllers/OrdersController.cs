using BistaiPaperTrading.Api.Security;
using BistaiPaperTrading.Application.DTOs;
using BistaiPaperTrading.Application.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace BistaiPaperTrading.Api.Controllers;

[ApiController]
[Authorize]
[EnableRateLimiting("orders")]
[Route("api/orders")]
public sealed class OrdersController(
    TradingService tradingService,
    LimitOrderService limitOrderService) : ControllerBase
{
    /// <summary>
    /// Executes a virtual BIST stock buy order in TRY (idempotent).
    /// </summary>
    [HttpPost("buy")]
    [ProducesResponseType(typeof(OrderResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<OrderResponse>> Buy(
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromBody] BuyOrderRequest request,
        CancellationToken cancellationToken)
    {
        var result = await tradingService.BuyAsync(request, User.GetOwnerId(), idempotencyKey, cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// Executes a virtual BIST stock sell order in TRY (idempotent).
    /// </summary>
    [HttpPost("sell")]
    [ProducesResponseType(typeof(OrderResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<OrderResponse>> Sell(
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromBody] SellOrderRequest request,
        CancellationToken cancellationToken)
    {
        var result = await tradingService.SellAsync(request, User.GetOwnerId(), idempotencyKey, cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// Places a pending virtual BIST limit buy or sell order (idempotent).
    /// </summary>
    [HttpPost("limit")]
    [ProducesResponseType(typeof(LimitOrderResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<LimitOrderResponse>> CreateLimitOrder(
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromBody] CreateLimitOrderRequest request,
        CancellationToken cancellationToken)
    {
        var result = await limitOrderService.PlaceLimitOrderAsync(
            request, User.GetOwnerId(), idempotencyKey, cancellationToken);
        return StatusCode(StatusCodes.Status201Created, result);
    }

    /// <summary>
    /// Cancels a pending limit order owned by the authenticated caller.
    /// </summary>
    [HttpDelete("limit/{orderId:guid}")]
    [ProducesResponseType(typeof(LimitOrderResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<LimitOrderResponse>> CancelLimitOrder(
        [FromRoute] Guid orderId,
        CancellationToken cancellationToken)
    {
        var result = await limitOrderService.CancelLimitOrderAsync(
            orderId, User.GetOwnerId(), cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// Evaluates pending limit orders against current market prices and executes triggered orders.
    /// </summary>
    [HttpPost("limit/match")]
    [ProducesResponseType(typeof(MatchLimitOrdersResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<MatchLimitOrdersResponse>> MatchLimitOrders(
        [FromQuery] Guid? accountId,
        [FromQuery] string? symbol,
        CancellationToken cancellationToken)
    {
        var result = await limitOrderService.MatchPendingOrdersAsync(
            User.GetOwnerId(), accountId, symbol, cancellationToken);
        return Ok(result);
    }
}
