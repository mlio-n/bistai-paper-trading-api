using BistaiPaperTrading.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BistaiPaperTrading.Infrastructure.Persistence.Configurations;

public sealed class LedgerTransactionConfiguration : IEntityTypeConfiguration<LedgerTransaction>
{
    public void Configure(EntityTypeBuilder<LedgerTransaction> builder)
    {
        builder.ToTable("ledger_transactions");

        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).HasColumnName("id");
        builder.Property(t => t.PrimaryAccountId).HasColumnName("primary_account_id").IsRequired();
        builder.Property(t => t.Type).HasColumnName("type").HasConversion<int>().IsRequired();
        builder.Property(t => t.Currency).HasColumnName("currency").HasMaxLength(3).IsRequired();
        builder.Property(t => t.Symbol).HasColumnName("symbol").HasMaxLength(12);
        builder.Property(t => t.Quantity).HasColumnName("quantity").HasPrecision(18, 4);
        builder.Property(t => t.PricePerShare).HasColumnName("price_per_share").HasPrecision(18, 4);
        builder.Property(t => t.TotalAmount).HasColumnName("total_amount").HasPrecision(18, 4).IsRequired();
        builder.Property(t => t.RealizedPnl).HasColumnName("realized_pnl").HasPrecision(18, 4);
        builder.Property(t => t.Description).HasColumnName("description").HasMaxLength(250).IsRequired();
        builder.Property(t => t.IdempotencyKey).HasColumnName("idempotency_key").HasMaxLength(128);
        builder.Property(t => t.CreatedAt).HasColumnName("created_at").IsRequired();

        builder.HasIndex(t => new { t.PrimaryAccountId, t.CreatedAt });
    }
}
