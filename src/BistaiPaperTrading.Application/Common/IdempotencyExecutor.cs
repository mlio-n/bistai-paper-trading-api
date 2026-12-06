using System.Data;
using BistaiPaperTrading.Domain.Entities;
using BistaiPaperTrading.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace BistaiPaperTrading.Application.Common;

public sealed class IdempotencyExecutor(IAppDbContext db)
{
    public async Task<TResponse> ExecuteAsync<TRequest, TResponse>(
        Guid accountId,
        string operation,
        string? idempotencyKey,
        TRequest request,
        Func<DateTimeOffset, Task<TResponse>> action,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            throw new MissingIdempotencyKeyException();
        }

        var normalizedKey = idempotencyKey.Trim();
        var requestHash = RequestHasher.ComputeHash(request);

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

        var existing = await db.IdempotencyRecords
            .AsNoTracking()
            .FirstOrDefaultAsync(
                r => r.AccountId == accountId && r.Operation == operation && r.Key == normalizedKey,
                cancellationToken);

        if (existing is not null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ResolveExisting<TResponse>(existing, requestHash);
        }

        try
        {
            var now = DateTimeOffset.UtcNow;
            var response = await action(now);

            db.IdempotencyRecords.Add(new IdempotencyRecord
            {
                Id = Guid.NewGuid(),
                AccountId = accountId,
                Operation = operation,
                Key = normalizedKey,
                RequestHash = requestHash,
                ResponseStatusCode = 200,
                ResponseBody = RequestHasher.SerializeResponse(response),
                CreatedAt = now
            });

            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return response;
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            await transaction.RollbackAsync(cancellationToken);

            var winner = await db.IdempotencyRecords
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    r => r.AccountId == accountId && r.Operation == operation && r.Key == normalizedKey,
                    cancellationToken);

            if (winner is not null)
            {
                return ResolveExisting<TResponse>(winner, requestHash);
            }

            throw;
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }

    private static TResponse ResolveExisting<TResponse>(IdempotencyRecord existing, string requestHash)
    {
        if (!string.Equals(existing.RequestHash, requestHash, StringComparison.Ordinal))
        {
            throw new IdempotencyConflictException(
                $"Idempotency-Key '{existing.Key}' was already used for '{existing.Operation}' with a different payload.");
        }

        return RequestHasher.DeserializeResponse<TResponse>(existing.ResponseBody);
    }

    private static bool IsUniqueViolation(DbUpdateException ex)
    {
        // PostgreSQL SQLSTATE 23505 = unique_violation
        var inner = ex.InnerException;
        var sqlStateProp = inner?.GetType().GetProperty("SqlState");
        var sqlState = sqlStateProp?.GetValue(inner) as string;
        return sqlState == "23505";
    }
}
