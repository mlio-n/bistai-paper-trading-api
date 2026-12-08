using System.Data;
using System.Globalization;
using BistaiPaperTrading.Application.Common;
using BistaiPaperTrading.Application.DTOs;
using BistaiPaperTrading.Domain.Constants;
using BistaiPaperTrading.Domain.Entities;
using BistaiPaperTrading.Domain.Enums;
using BistaiPaperTrading.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace BistaiPaperTrading.Application.Services;

public sealed class AccountService(
    IAppDbContext db,
    IdempotencyExecutor idempotency,
    IMarketPriceProvider priceProvider)
{
    public async Task<AccountResponse> CreateAccountAsync(
        CreateAccountRequest request,
        string ownerId,
        CancellationToken cancellationToken = default)
    {
        var initialBalance = decimal.Round(request.InitialBalance, 4, MidpointRounding.AwayFromZero);
        if (initialBalance < 0)
        {
            throw new DomainValidationException("Initial balance cannot be negative.");
        }

        var now = DateTimeOffset.UtcNow;
        var account = new TradingAccount
        {
            Id = Guid.NewGuid(),
            OwnerId = ownerId,
            OwnerName = request.OwnerName.Trim(),
            AccountType = AccountType.User,
            Currency = SystemConstants.Currency,
            CashBalance = initialBalance,
            CreatedAt = now,
            UpdatedAt = now
        };

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        try
        {
            db.TradingAccounts.Add(account);

            if (initialBalance > 0)
            {
                await db.AdjustCashUncheckedAsync(
                    SystemConstants.SystemClearingAccountId,
                    -initialBalance,
                    now,
                    cancellationToken);

                var ledgerTx = LedgerTransaction.CreateBalanced(
                    primaryAccountId: account.Id,
                    type: TransactionType.Deposit,
                    totalAmount: initialBalance,
                    description: "Initial virtual TRY deposit",
                    debitAccountId: SystemConstants.SystemClearingAccountId,
                    creditAccountId: account.Id,
                    createdAt: now);

                db.LedgerTransactions.Add(ledgerTx);
            }

            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }

        return new AccountResponse(
            account.Id,
            account.OwnerName,
            account.Currency,
            account.CashBalance,
            account.CreatedAt,
            account.UpdatedAt,
            Array.Empty<PositionDto>());
    }

    public async Task<DepositResponse> DepositAsync(
        Guid accountId,
        string ownerId,
        DepositRequest request,
        string? idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        var amount = decimal.Round(request.Amount, 4, MidpointRounding.AwayFromZero);
        if (amount <= 0)
        {
            throw new DomainValidationException("Deposit amount must be greater than zero.");
        }

        await EnsureOwnershipAsync(accountId, ownerId, cancellationToken);

        return await idempotency.ExecuteAsync(
            accountId,
            operation: "DEPOSIT",
            idempotencyKey,
            request,
            async now =>
            {
                var updatedRows = await db.AdjustCashUncheckedAsync(accountId, amount, now, cancellationToken);
                if (updatedRows == 0)
                {
                    throw new AccountNotFoundException(accountId);
                }

                await db.AdjustCashUncheckedAsync(
                    SystemConstants.SystemClearingAccountId,
                    -amount,
                    now,
                    cancellationToken);

                var ledgerTx = LedgerTransaction.CreateBalanced(
                    primaryAccountId: accountId,
                    type: TransactionType.Deposit,
                    totalAmount: amount,
                    description: string.IsNullOrWhiteSpace(request.Description)
                        ? "Virtual TRY deposit"
                        : request.Description.Trim(),
                    debitAccountId: SystemConstants.SystemClearingAccountId,
                    creditAccountId: accountId,
                    idempotencyKey: idempotencyKey!.Trim(),
                    createdAt: now);

                db.LedgerTransactions.Add(ledgerTx);

                var newBalance = await db.TradingAccounts
                    .Where(a => a.Id == accountId)
                    .Select(a => a.CashBalance)
                    .FirstAsync(cancellationToken);

                return new DepositResponse(
                    ledgerTx.Id,
                    accountId,
                    amount,
                    SystemConstants.Currency,
                    newBalance,
                    now);
            },
            cancellationToken);
    }

    public async Task<AccountResponse> GetAccountAsync(
        Guid accountId,
        string ownerId,
        CancellationToken cancellationToken = default)
    {
        var account = await db.TradingAccounts
            .AsNoTracking()
            .Include(a => a.Positions.Where(p => p.Quantity > 0))
            .FirstOrDefaultAsync(a => a.Id == accountId && a.AccountType == AccountType.User, cancellationToken)
            ?? throw new AccountNotFoundException(accountId);

        if (!string.Equals(account.OwnerId, ownerId, StringComparison.Ordinal))
        {
            throw new AccountAccessDeniedException(accountId);
        }

        var positions = account.Positions
            .OrderBy(p => p.Symbol)
            .Select(p => new PositionDto(p.Symbol, p.Quantity, p.AverageCost, p.RealizedPnl, p.UpdatedAt))
            .ToList();

        return new AccountResponse(
            account.Id,
            account.OwnerName,
            account.Currency,
            account.CashBalance,
            account.CreatedAt,
            account.UpdatedAt,
            positions);
    }

    public async Task<PortfolioSummaryResponse> GetPortfolioAsync(
        Guid accountId,
        string ownerId,
        string? pricesQuery,
        CancellationToken cancellationToken = default)
    {
        var priceOverrides = ParsePriceOverrides(pricesQuery);

        var account = await db.TradingAccounts
            .AsNoTracking()
            .Include(a => a.Positions)
            .FirstOrDefaultAsync(a => a.Id == accountId && a.AccountType == AccountType.User, cancellationToken)
            ?? throw new AccountNotFoundException(accountId);

        if (!string.Equals(account.OwnerId, ownerId, StringComparison.Ordinal))
        {
            throw new AccountAccessDeniedException(accountId);
        }

        var totalRealizedPnl = account.Positions.Sum(p => p.RealizedPnl);

        var openPositions = new List<PortfolioPositionDto>();
        foreach (var p in account.Positions.Where(p => p.Quantity > 0).OrderBy(p => p.Symbol))
        {
            decimal marketPrice;
            string priceSource;

            if (priceOverrides.TryGetValue(p.Symbol, out var providedPrice))
            {
                marketPrice = providedPrice;
                priceSource = "Provided";
            }
            else if (await priceProvider.GetLatestPriceAsync(p.Symbol, cancellationToken) is { } providerPrice)
            {
                marketPrice = decimal.Round(providerPrice, 4, MidpointRounding.AwayFromZero);
                priceSource = "MarketProvider";
            }
            else
            {
                marketPrice = p.AverageCost;
                priceSource = "AverageCost";
            }

            var costBasis = decimal.Round(p.Quantity * p.AverageCost, 4, MidpointRounding.AwayFromZero);
            var marketValue = decimal.Round(p.Quantity * marketPrice, 4, MidpointRounding.AwayFromZero);
            var unrealizedPnl = marketValue - costBasis;
            var unrealizedPnlPercent = costBasis > 0m
                ? decimal.Round((unrealizedPnl / costBasis) * 100m, 4, MidpointRounding.AwayFromZero)
                : 0m;

            openPositions.Add(new PortfolioPositionDto(
                p.Symbol,
                p.Quantity,
                p.AverageCost,
                marketPrice,
                priceSource,
                costBasis,
                marketValue,
                unrealizedPnl,
                unrealizedPnlPercent,
                p.RealizedPnl));
        }

        var totalInvestedCost = openPositions.Sum(p => p.CostBasis);
        var totalMarketValue = openPositions.Sum(p => p.MarketValue);
        var totalEquity = account.CashBalance + totalMarketValue;
        var totalUnrealizedPnl = totalMarketValue - totalInvestedCost;
        var totalUnrealizedPnlPercent = totalInvestedCost > 0m
            ? decimal.Round((totalUnrealizedPnl / totalInvestedCost) * 100m, 4, MidpointRounding.AwayFromZero)
            : 0m;

        return new PortfolioSummaryResponse(
            account.Id,
            account.OwnerName,
            account.Currency,
            account.CashBalance,
            totalInvestedCost,
            totalMarketValue,
            totalEquity,
            totalRealizedPnl,
            totalUnrealizedPnl,
            totalUnrealizedPnlPercent,
            openPositions);
    }

    public async Task<PagedResponse<LedgerTransactionDto>> GetLedgerAsync(
        Guid accountId,
        string ownerId,
        LedgerQueryParameters query,
        CancellationToken cancellationToken = default)
    {
        if (query.Page < 1)
        {
            throw new DomainValidationException("Page must be greater than or equal to 1.");
        }

        if (query.PageSize is < 1 or > 100)
        {
            throw new DomainValidationException("PageSize must be between 1 and 100.");
        }

        if (query.From.HasValue && query.To.HasValue && query.From > query.To)
        {
            throw new DomainValidationException("'from' date cannot be later than 'to' date.");
        }

        TransactionType? parsedType = null;
        if (!string.IsNullOrWhiteSpace(query.Type))
        {
            if (!Enum.TryParse<TransactionType>(query.Type.Trim(), ignoreCase: true, out var typeValue))
            {
                throw new DomainValidationException(
                    $"Invalid transaction type '{query.Type}'. Allowed values: Deposit, Buy, Sell.");
            }

            parsedType = typeValue;
        }

        await EnsureOwnershipAsync(accountId, ownerId, cancellationToken);

        var filterable = db.LedgerTransactions
            .AsNoTracking()
            .Where(t => t.PrimaryAccountId == accountId);

        if (parsedType.HasValue)
        {
            filterable = filterable.Where(t => t.Type == parsedType.Value);
        }

        if (!string.IsNullOrWhiteSpace(query.Symbol))
        {
            var normalizedSymbol = query.Symbol.Trim().ToUpperInvariant();
            filterable = filterable.Where(t => t.Symbol == normalizedSymbol);
        }

        if (query.From.HasValue)
        {
            filterable = filterable.Where(t => t.CreatedAt >= query.From.Value);
        }

        if (query.To.HasValue)
        {
            filterable = filterable.Where(t => t.CreatedAt <= query.To.Value);
        }

        var totalCount = await filterable.CountAsync(cancellationToken);

        var transactions = await filterable
            .Include(t => t.Entries)
            .OrderByDescending(t => t.CreatedAt)
            .ThenByDescending(t => t.Id)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync(cancellationToken);

        var items = transactions.Select(t => new LedgerTransactionDto(
            t.Id,
            t.Type.ToString(),
            t.Currency,
            t.Symbol,
            t.Quantity,
            t.PricePerShare,
            t.TotalAmount,
            t.RealizedPnl,
            t.Description,
            t.IdempotencyKey,
            t.CreatedAt,
            t.Entries
                .OrderBy(e => e.Direction)
                .Select(e => new LedgerEntryDto(
                    e.Id,
                    e.AccountId,
                    e.Direction.ToString(),
                    e.Amount,
                    e.Currency,
                    e.CreatedAt))
                .ToList()))
            .ToList();

        var totalPages = totalCount == 0 ? 0 : (int)Math.Ceiling(totalCount / (double)query.PageSize);

        return new PagedResponse<LedgerTransactionDto>(
            items,
            query.Page,
            query.PageSize,
            totalCount,
            totalPages,
            HasNextPage: query.Page < totalPages,
            HasPreviousPage: query.Page > 1 && totalPages > 0);
    }

    private async Task EnsureOwnershipAsync(Guid accountId, string ownerId, CancellationToken cancellationToken)
    {
        var accountOwner = await db.TradingAccounts
            .AsNoTracking()
            .Where(a => a.Id == accountId && a.AccountType == AccountType.User)
            .Select(a => a.OwnerId)
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new AccountNotFoundException(accountId);

        if (!string.Equals(accountOwner, ownerId, StringComparison.Ordinal))
        {
            throw new AccountAccessDeniedException(accountId);
        }
    }

    private static Dictionary<string, decimal> ParsePriceOverrides(string? pricesQuery)
    {
        var result = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(pricesQuery))
        {
            return result;
        }

        var pairs = pricesQuery.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var pair in pairs)
        {
            var parts = pair.Split(':', StringSplitOptions.TrimEntries);
            if (parts.Length != 2 || string.IsNullOrWhiteSpace(parts[0]))
            {
                throw new DomainValidationException(
                    $"Invalid prices format '{pair}'. Expected comma-separated 'SYMBOL:PRICE' pairs (e.g., THYAO:275.50,ASELS:92.00).");
            }

            if (!decimal.TryParse(parts[1], NumberStyles.Number, CultureInfo.InvariantCulture, out var parsedPrice) || parsedPrice <= 0m)
            {
                throw new DomainValidationException(
                    $"Invalid market price '{parts[1]}' for symbol '{parts[0]}'. Price must be greater than zero.");
            }

            result[parts[0].ToUpperInvariant()] = decimal.Round(parsedPrice, 4, MidpointRounding.AwayFromZero);
        }

        return result;
    }
}
