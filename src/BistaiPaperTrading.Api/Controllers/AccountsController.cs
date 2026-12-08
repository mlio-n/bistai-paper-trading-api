using BistaiPaperTrading.Api.Security;
using BistaiPaperTrading.Application.DTOs;
using BistaiPaperTrading.Application.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace BistaiPaperTrading.Api.Controllers;

[ApiController]
[Authorize]
[EnableRateLimiting("api")]
[Route("api/accounts")]
public sealed class AccountsController(
    AccountService accountService,
    LimitOrderService limitOrderService) : ControllerBase
{
    /// <summary>
    /// Creates a new virtual TRY paper trading account owned by the authenticated caller.
    /// </summary>
    [HttpPost]
    [ProducesResponseType(typeof(AccountResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<AccountResponse>> CreateAccount(
        [FromBody] CreateAccountRequest request,
        CancellationToken cancellationToken)
    {
        var result = await accountService.CreateAccountAsync(request, User.GetOwnerId(), cancellationToken);
        return CreatedAtAction(nameof(GetAccount), new { accountId = result.Id }, result);
    }

    /// <summary>
    /// Deposits virtual TRY funds into an existing trading account (idempotent).
    /// </summary>
    [HttpPost("{accountId:guid}/deposit")]
    [ProducesResponseType(typeof(DepositResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DepositResponse>> Deposit(
        [FromRoute] Guid accountId,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromBody] DepositRequest request,
        CancellationToken cancellationToken)
    {
        var result = await accountService.DepositAsync(accountId, User.GetOwnerId(), request, idempotencyKey, cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// Retrieves current TRY cash balance and active stock positions for an account.
    /// </summary>
    [HttpGet("{accountId:guid}")]
    [ProducesResponseType(typeof(AccountResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AccountResponse>> GetAccount(
        [FromRoute] Guid accountId,
        CancellationToken cancellationToken)
    {
        var result = await accountService.GetAccountAsync(accountId, User.GetOwnerId(), cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// Retrieves portfolio valuation with realized and unrealized P&amp;L.
    /// Optional query format for mark-to-market prices: ?prices=THYAO:275.50,ASELS:92.00
    /// </summary>
    [HttpGet("{accountId:guid}/portfolio")]
    [ProducesResponseType(typeof(PortfolioSummaryResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PortfolioSummaryResponse>> GetPortfolio(
        [FromRoute] Guid accountId,
        [FromQuery] string? prices,
        CancellationToken cancellationToken)
    {
        var result = await accountService.GetPortfolioAsync(accountId, User.GetOwnerId(), prices, cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// Retrieves paginated and filterable immutable double-entry ledger history for an account.
    /// </summary>
    [HttpGet("{accountId:guid}/ledger")]
    [ProducesResponseType(typeof(PagedResponse<LedgerTransactionDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PagedResponse<LedgerTransactionDto>>> GetLedger(
        [FromRoute] Guid accountId,
        [FromQuery] LedgerQueryParameters query,
        CancellationToken cancellationToken)
    {
        var result = await accountService.GetLedgerAsync(accountId, User.GetOwnerId(), query, cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// Lists pending, filled, and cancelled limit orders for an account.
    /// </summary>
    [HttpGet("{accountId:guid}/orders/limit")]
    [ProducesResponseType(typeof(IReadOnlyList<LimitOrderResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<LimitOrderResponse>>> GetLimitOrders(
        [FromRoute] Guid accountId,
        [FromQuery] string? status,
        CancellationToken cancellationToken)
    {
        var result = await limitOrderService.GetAccountLimitOrdersAsync(
            accountId, User.GetOwnerId(), status, cancellationToken);
        return Ok(result);
    }
}
