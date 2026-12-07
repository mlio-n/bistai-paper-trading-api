using BistaiPaperTrading.Domain.Constants;
using BistaiPaperTrading.Domain.Entities;
using BistaiPaperTrading.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BistaiPaperTrading.Infrastructure.Persistence.Configurations;

public sealed class TradingAccountConfiguration : IEntityTypeConfiguration<TradingAccount>
{
    public void Configure(EntityTypeBuilder<TradingAccount> builder)
    {
        builder.ToTable("trading_accounts", table =>
        {
            table.HasCheckConstraint(
                "ck_trading_accounts_user_non_negative_balance",
                $"account_type <> {(int)AccountType.User} OR cash_balance >= 0");
        });

        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).HasColumnName("id");
        builder.Property(a => a.OwnerId).HasColumnName("owner_id").HasMaxLength(64).IsRequired();
        builder.Property(a => a.OwnerName).HasColumnName("owner_name").HasMaxLength(100).IsRequired();
        builder.Property(a => a.AccountType).HasColumnName("account_type").HasConversion<int>().IsRequired();
        builder.Property(a => a.Currency).HasColumnName("currency").HasMaxLength(3).IsRequired();
        builder.Property(a => a.CashBalance).HasColumnName("cash_balance").HasPrecision(18, 4).IsRequired();
        builder.Property(a => a.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(a => a.UpdatedAt).HasColumnName("updated_at").IsRequired();
        builder.Property(a => a.RowVersion).IsRowVersion();

        builder.HasIndex(a => a.OwnerId);

        builder.HasData(new TradingAccount
        {
            Id = SystemConstants.SystemClearingAccountId,
            OwnerId = SystemConstants.SystemClearingOwnerId,
            OwnerName = SystemConstants.SystemClearingOwnerName,
            AccountType = AccountType.SystemClearing,
            Currency = SystemConstants.Currency,
            CashBalance = 0m,
            CreatedAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            UpdatedAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)
        });
    }
}
