using AccessAudit.AuditAndCompliance.Domain.Policies;
using AccessAudit.AuditAndCompliance.Domain.States;
using AccessAudit.AuditAndCompliance.Domain.ValueObjects;
using AuditedVersion = AccessAudit.AuditAndCompliance.Domain.ValueObjects.WcagVersion;

namespace AccessAudit.AuditAndCompliance.Domain.Aggregates;

public sealed class ComplianceReport
{
    private readonly List<string> _screenshotReferences = [];

    public ComplianceReportId Identity { get; private set; }
    public ProjectId ProjectIdentity { get; private set; }
    public AuditScopeId AuditScopeIdentity { get; private set; }
    public WebsiteUrl Url { get; private set; } = null!;
    public string DomSnapshot { get; private set; } = null!;
    public AuditedVersion Version { get; private set; } = null!;
    public AuditScore Score { get; private set; } = null!;
    public int ViolationCount { get; private set; }
    public ComplianceEvaluationStatus Status { get; private set; }
    public string? LastReevaluationReason { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public IReadOnlyCollection<string> ScreenshotReferences => _screenshotReferences.AsReadOnly();

    private ComplianceReport() { }

    public ComplianceReport(ProjectId projectId, AuditScopeId auditScopeId, WebsiteUrl url, AuditedVersion version,
        string? domSnapshot, IEnumerable<string> screenshotReferences, IEnumerable<IWcagScoringPolicy> policies,
        DateTimeOffset evaluatedAtUtc)
    {
        var dom = new ParsedDom(domSnapshot); // Rejects an empty DOM before any state is assigned.
        Identity = new ComplianceReportId(Guid.NewGuid());
        ProjectIdentity = projectId;
        AuditScopeIdentity = auditScopeId;
        Url = url;
        DomSnapshot = domSnapshot!;
        _screenshotReferences.AddRange(screenshotReferences);
        Evaluate(dom, version, policies, evaluatedAtUtc);
    }

    public void Reevaluate(AuditedVersion targetVersion, string reason, IEnumerable<IWcagScoringPolicy> policies,
        DateTimeOffset evaluatedAtUtc)
    {
        Evaluate(new ParsedDom(DomSnapshot), targetVersion, policies, evaluatedAtUtc);
        LastReevaluationReason = reason;
    }

    private void Evaluate(ParsedDom dom, AuditedVersion version, IEnumerable<IWcagScoringPolicy> policies,
        DateTimeOffset evaluatedAtUtc)
    {
        var policy = policies.Single(p => p.IsApplicable(version));
        Version = version;
        ViolationCount = policy.CountViolations(dom);
        Score = policy.CalculateScore(dom);
        Status = ComplianceEvaluationStatus.Completed;
        UpdatedAtUtc = evaluatedAtUtc;
    }
}
