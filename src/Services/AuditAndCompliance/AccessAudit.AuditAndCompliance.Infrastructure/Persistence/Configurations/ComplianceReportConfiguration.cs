using AccessAudit.AuditAndCompliance.Domain.Aggregates;
using AccessAudit.AuditAndCompliance.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AccessAudit.AuditAndCompliance.Infrastructure.Persistence.Configurations;

internal sealed class ComplianceReportConfiguration : IEntityTypeConfiguration<ComplianceReport>
{
    public void Configure(EntityTypeBuilder<ComplianceReport> builder)
    {
        builder.ToTable("ComplianceReports");
        builder.HasKey(r => r.Identity);
        builder.Property(r => r.Identity).HasColumnName("Id")
            .HasConversion(id => id.Value, value => new ComplianceReportId(value)).ValueGeneratedNever();
        // References to ProjectManagement data: plain values, deliberately without foreign keys (FF-05).
        builder.Property(r => r.ProjectIdentity).HasColumnName("ProjectId")
            .HasConversion(id => id.Value, value => new ProjectId(value));
        builder.Property(r => r.AuditScopeIdentity).HasColumnName("AuditScopeId")
            .HasConversion(id => id.Value, value => new AuditScopeId(value));
        builder.Property(r => r.Url).HasColumnName("WebsiteUrl")
            .HasConversion(url => url.Value, value => new WebsiteUrl(value)).HasMaxLength(2048);
        builder.Property(r => r.Version).HasColumnName("WcagVersion")
            .HasConversion(version => version.Version, value => new WcagVersion(value)).HasMaxLength(3);
        builder.Property(r => r.Score).HasColumnName("AuditScore")
            .HasConversion(score => score.Score, value => new AuditScore(value));
        builder.Property(r => r.Status).HasConversion<string>().HasMaxLength(16);
        builder.Property(r => r.LastReevaluationReason).HasMaxLength(500);
        builder.Ignore(r => r.ScreenshotReferences);
        builder.PrimitiveCollection<List<string>>("_screenshotReferences").HasColumnName("ScreenshotReferences");
        builder.HasIndex(r => r.ProjectIdentity);
    }
}
