using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AccessAudit.AuditAndCompliance.Infrastructure.Persistence.Configurations;

internal sealed class IdempotentRequestConfiguration : IEntityTypeConfiguration<IdempotentRequest>
{
    public void Configure(EntityTypeBuilder<IdempotentRequest> builder)
    {
        builder.ToTable("IdempotentRequests", table => table.HasCheckConstraint(
            "CK_IdempotentRequests_Status", "[Status] IN ('InProgress', 'Completed')"));
        builder.HasKey(r => new { r.IdempotencyKey, r.EndpointRoute });
        builder.Property(r => r.EndpointRoute).HasMaxLength(200);
        builder.Property(r => r.RequestPayloadHash).HasColumnType("char(64)");
        builder.Property(r => r.Status).HasMaxLength(16);
        builder.Property(r => r.ResponseContentType).HasMaxLength(100);
        builder.Property(r => r.ResponseLocation).HasMaxLength(2048);
        // A worker whose stale reservation was taken over must not complete somebody else's record.
        builder.Property(r => r.CreatedAtUtc).IsConcurrencyToken();
        builder.HasIndex(r => r.ExpiresAtUtc);
    }
}
