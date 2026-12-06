using BistaiPaperTrading.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BistaiPaperTrading.Infrastructure.Persistence.Configurations;

public sealed class IdempotencyRecordConfiguration : IEntityTypeConfiguration<IdempotencyRecord>
{
    public void Configure(EntityTypeBuilder<IdempotencyRecord> builder)
    {
        builder.ToTable("idempotency_records");

        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).HasColumnName("id");
        builder.Property(r => r.AccountId).HasColumnName("account_id").IsRequired();
        builder.Property(r => r.Operation).HasColumnName("operation").HasMaxLength(32).IsRequired();
        builder.Property(r => r.Key).HasColumnName("key").HasMaxLength(128).IsRequired();
        builder.Property(r => r.RequestHash).HasColumnName("request_hash").HasMaxLength(64).IsRequired();
        builder.Property(r => r.ResponseStatusCode).HasColumnName("response_status_code").IsRequired();
        builder.Property(r => r.ResponseBody).HasColumnName("response_body").HasColumnType("jsonb").IsRequired();
        builder.Property(r => r.CreatedAt).HasColumnName("created_at").IsRequired();

        builder.HasIndex(r => new { r.AccountId, r.Operation, r.Key }).IsUnique();
    }
}
