using BistaiPaperTrading.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BistaiPaperTrading.Infrastructure.Persistence.Configurations;

public sealed class LimitOrderConfiguration : IEntityTypeConfiguration<LimitOrder>
{
    public void Configure(EntityTypeBuilder<LimitOrder> builder)
    {
        builder.ToTable("limit_orders", table =>
        {
            table.HasCheckConstraint("ck_limit_orders_positive_quantity", "quantity > 0");
            table.HasCheckConstraint("ck_limit_orders_positive_limit_price", "limit_price > 0");
        });

        builder.HasKey(o => o.Id);
        builder.Property(o => o.Id).HasColumnName("id");
        builder.Property(o => o.AccountId).HasColumnName("account_id").IsRequired();
        builder.Property(o => o.Symbol).HasColumnName("symbol").HasMaxLength(12).IsRequired();
        builder.Property(o => o.Side).HasColumnName("side").HasConversion<int>().IsRequired();
        builder.Property(o => o.Quantity).HasColumnName("quantity").HasPrecision(18, 4).IsRequired();
        builder.Property(o => o.LimitPrice).HasColumnName("limit_price").HasPrecision(18, 4).IsRequired();
        builder.Property(o => o.Status).HasColumnName("status").HasConversion<int>().IsRequired();
        builder.Property(o => o.ExecutionPrice).HasColumnName("execution_price").HasPrecision(18, 4);
        builder.Property(o => o.FilledTransactionId).HasColumnName("filled_transaction_id");
        builder.Property(o => o.FailureReason).HasColumnName("failure_reason").HasMaxLength(500);
        builder.Property(o => o.IdempotencyKey).HasColumnName("idempotency_key").HasMaxLength(128);
        builder.Property(o => o.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(o => o.FilledAt).HasColumnName("filled_at");
        builder.Property(o => o.CancelledAt).HasColumnName("cancelled_at");
        builder.Property(o => o.RowVersion).IsRowVersion();

        builder.HasIndex(o => new { o.AccountId, o.CreatedAt });
        builder.HasIndex(o => new { o.Status, o.Symbol });

        builder.HasOne(o => o.Account)
            .WithMany()
            .HasForeignKey(o => o.AccountId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
