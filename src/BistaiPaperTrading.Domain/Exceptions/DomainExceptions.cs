namespace BistaiPaperTrading.Domain.Exceptions;

public abstract class DomainException(string message) : Exception(message);

public sealed class DomainValidationException(string message) : DomainException(message);

public sealed class AccountNotFoundException(Guid accountId)
    : DomainException($"Trading account '{accountId}' was not found.");

public sealed class AccountAccessDeniedException(Guid accountId)
    : DomainException($"Access to trading account '{accountId}' is forbidden.");

public sealed class InsufficientFundsException(Guid accountId, decimal required, decimal available)
    : DomainException($"Insufficient TRY balance in account '{accountId}'. Required: {required:F4}, Available: {available:F4}.");

public sealed class InsufficientSharesException(Guid accountId, string symbol, decimal required, decimal available)
    : DomainException($"Insufficient '{symbol}' shares in account '{accountId}'. Required: {required:F4}, Available: {available:F4}.");

public sealed class IdempotencyConflictException(string message) : DomainException(message);

public sealed class MissingIdempotencyKeyException()
    : DomainException("The 'Idempotency-Key' header is required for this operation.");

public sealed class LimitOrderNotFoundException(Guid orderId)
    : DomainException($"Limit order '{orderId}' was not found.");

public sealed class InvalidOrderStateException(string message) : DomainException(message);
