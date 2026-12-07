using BistaiPaperTrading.Domain.Constants;
using BistaiPaperTrading.Domain.Enums;
using BistaiPaperTrading.Domain.Exceptions;

namespace BistaiPaperTrading.Domain.Entities;

public sealed class LedgerTransaction
{
    public Guid Id { get; set; }
    public Guid PrimaryAccountId { get; set; }
    public TransactionType Type { get; set; }
    public string Currency { get; set; } = SystemConstants.Currency;
    public string? Symbol { get; set; }
    public decimal? Quantity { get; set; }
    public decimal? PricePerShare { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal? RealizedPnl { get; set; }
    public string Description { get; set; } = string.Empty;
    public string? IdempotencyKey { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    public ICollection<LedgerEntry> Entries { get; set; } = new List<LedgerEntry>();

    public static LedgerTransaction CreateBalanced(
        Guid primaryAccountId,
        TransactionType type,
        decimal totalAmount,
        string description,
        Guid debitAccountId,
        Guid creditAccountId,
        string? symbol = null,
        decimal? quantity = null,
        decimal? pricePerShare = null,
        decimal? realizedPnl = null,
        string? idempotencyKey = null,
        DateTimeOffset? createdAt = null)
    {
        if (totalAmount <= 0)
        {
            throw new DomainValidationException("Transaction amount must be greater than zero.");
        }

        if (debitAccountId == creditAccountId)
        {
            throw new DomainValidationException("Debit and credit accounts must be distinct.");
        }

        var now = createdAt ?? DateTimeOffset.UtcNow;
        var txId = Guid.NewGuid();

        var transaction = new LedgerTransaction
        {
            Id = txId,
            PrimaryAccountId = primaryAccountId,
            Type = type,
            Currency = SystemConstants.Currency,
            Symbol = symbol,
            Quantity = quantity,
            PricePerShare = pricePerShare,
            TotalAmount = totalAmount,
            RealizedPnl = realizedPnl,
            Description = description,
            IdempotencyKey = idempotencyKey,
            CreatedAt = now
        };

        transaction.Entries.Add(new LedgerEntry
        {
            Id = Guid.NewGuid(),
            TransactionId = txId,
            AccountId = debitAccountId,
            Direction = EntryDirection.Debit,
            Amount = totalAmount,
            Currency = SystemConstants.Currency,
            CreatedAt = now
        });

        transaction.Entries.Add(new LedgerEntry
        {
            Id = Guid.NewGuid(),
            TransactionId = txId,
            AccountId = creditAccountId,
            Direction = EntryDirection.Credit,
            Amount = totalAmount,
            Currency = SystemConstants.Currency,
            CreatedAt = now
        });

        transaction.EnsureBalanced();
        return transaction;
    }

    public void EnsureBalanced()
    {
        var debits = Entries.Where(e => e.Direction == EntryDirection.Debit).Sum(e => e.Amount);
        var credits = Entries.Where(e => e.Direction == EntryDirection.Credit).Sum(e => e.Amount);

        if (Entries.Count < 2 || debits != credits || debits <= 0)
        {
            throw new DomainValidationException(
                $"Ledger transaction is unbalanced. Debits: {debits}, Credits: {credits}.");
        }
    }
}
