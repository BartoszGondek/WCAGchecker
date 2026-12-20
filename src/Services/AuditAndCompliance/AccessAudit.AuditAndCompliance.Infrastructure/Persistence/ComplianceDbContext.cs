using AccessAudit.AuditAndCompliance.Domain.Aggregates;
using Microsoft.EntityFrameworkCore;

namespace AccessAudit.AuditAndCompliance.Infrastructure.Persistence;

internal sealed class ComplianceDbContext(DbContextOptions<ComplianceDbContext> options) : DbContext(options)
{
    public DbSet<ComplianceReport> Reports => Set<ComplianceReport>();
    public DbSet<IdempotentRequest> IdempotentRequests => Set<IdempotentRequest>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("auditandcompliance");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ComplianceDbContext).Assembly);
    }
}
