using BistaiPaperTrading.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BistaiPaperTrading.Infrastructure.Persistence.Configurations;

public sealed class PositionConfiguration : IEntityTypeConfiguration<Position>
{
    public void Configure(EntityTypeBuilder<Position> builder)
    {
        builder.ToTable("positions", table =>
        {
            table.HasCheckConstraint("ck_positions_non_negative_quantity", "quantity >= 0");
        });

        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).HasColumnName("id");
        builder.Property(p => p.AccountId).HasColumnName("account_id").IsRequired();
        builder.Property(p => p.Symbol).HasColumnName("symbol").HasMaxLength(12).IsRequired();
        builder.Property(p => p.Quantity).HasColumnName("quantity").HasPrecision(18, 4).IsRequired();
        builder.Property(p => p.AverageCost).HasColumnName("average_cost").HasPrecision(18, 4).IsRequired();
        builder.Property(p => p.RealizedPnl).HasColumnName("realized_pnl").HasPrecision(18, 4).HasDefaultValue(0m).IsRequired();
        builder.Property(p => p.UpdatedAt).HasColumnName("updated_at").IsRequired();
        builder.Property(p => p.RowVersion).IsRowVersion();

        builder.HasIndex(p => new { p.AccountId, p.Symbol }).IsUnique();

        builder.HasOne(p => p.Account)
            .WithMany(a => a.Positions)
            .HasForeignKey(p => p.AccountId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
