using BistaiPaperTrading.Domain.Exceptions;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BistaiPaperTrading.Api.Middleware;

public sealed class GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var (statusCode, title, detail) = exception switch
        {
            AccountNotFoundException ex => (StatusCodes.Status404NotFound, "Account Not Found", ex.Message),
            LimitOrderNotFoundException ex => (StatusCodes.Status404NotFound, "Limit Order Not Found", ex.Message),
            AccountAccessDeniedException ex => (StatusCodes.Status403Forbidden, "Forbidden", ex.Message),
            InsufficientFundsException ex => (StatusCodes.Status422UnprocessableEntity, "Insufficient Funds", ex.Message),
            InsufficientSharesException ex => (StatusCodes.Status422UnprocessableEntity, "Insufficient Shares", ex.Message),
            IdempotencyConflictException ex => (StatusCodes.Status409Conflict, "Idempotency Conflict", ex.Message),
            InvalidOrderStateException ex => (StatusCodes.Status409Conflict, "Invalid Order State", ex.Message),
            MissingIdempotencyKeyException ex => (StatusCodes.Status400BadRequest, "Missing Idempotency-Key", ex.Message),
            DomainValidationException ex => (StatusCodes.Status400BadRequest, "Validation Error", ex.Message),
            DbUpdateConcurrencyException => (
                StatusCodes.Status409Conflict,
                "Concurrency Conflict",
                "The resource was modified concurrently. Please retry the request."),
            _ => (
                StatusCodes.Status500InternalServerError,
                "Internal Server Error",
                "An unexpected error occurred while processing the request.")
        };

        if (statusCode >= 500)
        {
            logger.LogError(exception,
                "Unhandled exception while processing {Method} {Path} (CorrelationId: {CorrelationId})",
                httpContext.Request.Method, httpContext.Request.Path, httpContext.TraceIdentifier);
        }
        else
        {
            logger.LogWarning(
                "Request failed with {StatusCode} ({Title}) for CorrelationId {CorrelationId}: {Detail}",
                statusCode, title, httpContext.TraceIdentifier, detail);
        }

        var problemDetails = new ProblemDetails
        {
            Status = statusCode,
            Title = title,
            Detail = detail,
            Instance = httpContext.Request.Path
        };
        problemDetails.Extensions["correlationId"] = httpContext.TraceIdentifier;

        httpContext.Response.StatusCode = statusCode;
        await httpContext.Response.WriteAsJsonAsync(problemDetails, cancellationToken);
        return true;
    }
}
