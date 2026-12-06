using BistaiPaperTrading.Application.DTOs;
using BistaiPaperTrading.Application.Services;
using Microsoft.AspNetCore.Mvc;

namespace BistaiPaperTrading.Api.Controllers;

[ApiController]
[Route("api/accounts")]
public sealed class AccountsController(AccountService accountService) : ControllerBase
{
    /// <summary>
    /// Creates a new virtual TRY paper trading account.
    /// </summary>
    [HttpPost]
    [ProducesResponseType(typeof(AccountResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<AccountResponse>> CreateAccount(
        [FromBody] CreateAccountRequest request,
        CancellationToken cancellationToken)
    {
        var result = await accountService.CreateAccountAsync(request, cancellationToken);
        return CreatedAtAction(nameof(GetAccount), new { accountId = result.Id }, result);
    }

    /// <summary>
    /// Deposits virtual TRY funds into an existing trading account (idempotent).
    /// </summary>
    [HttpPost("{accountId:guid}/deposit")]
    [ProducesResponseType(typeof(DepositResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DepositResponse>> Deposit(
        [FromRoute] Guid accountId,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromBody] DepositRequest request,
        CancellationToken cancellationToken)
    {
        var result = await accountService.DepositAsync(accountId, request, idempotencyKey, cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// Retrieves current TRY cash balance and active stock positions for an account.
    /// </summary>
    [HttpGet("{accountId:guid}")]
    [ProducesResponseType(typeof(AccountResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AccountResponse>> GetAccount(
        [FromRoute] Guid accountId,
        CancellationToken cancellationToken)
    {
        var result = await accountService.GetAccountAsync(accountId, cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// Retrieves the immutable double-entry ledger history for an account.
    /// </summary>
    [HttpGet("{accountId:guid}/ledger")]
    [ProducesResponseType(typeof(IReadOnlyList<LedgerTransactionDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<LedgerTransactionDto>>> GetLedger(
        [FromRoute] Guid accountId,
        CancellationToken cancellationToken)
    {
        var result = await accountService.GetLedgerAsync(accountId, cancellationToken);
        return Ok(result);
    }
}
