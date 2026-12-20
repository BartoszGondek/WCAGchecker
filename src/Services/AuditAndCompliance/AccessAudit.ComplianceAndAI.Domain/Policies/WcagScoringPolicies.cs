using AccessAudit.AuditAndCompliance.Domain.ValueObjects;

namespace AccessAudit.AuditAndCompliance.Domain.Policies;

/// <summary>Strategy from docs/architecture/stateDiagram-ProjectAudit.md, section IV.</summary>
public interface IWcagScoringPolicy
{
    bool IsApplicable(WcagVersion version);
    int CountViolations(ParsedDom elements);
    AuditScore CalculateScore(ParsedDom elements);
}

/// <summary>Each WCAG version adds success criteria to the previous one, so the policies extend each other.</summary>
public class Wcag20ScoringPolicy : IWcagScoringPolicy
{
    private const int PenaltyPerViolation = 4;

    protected virtual WcagVersion Version => WcagVersion.V20;

    public bool IsApplicable(WcagVersion version) => version == Version;

    public virtual int CountViolations(ParsedDom elements)
        => elements.ImagesWithoutAlternative // SC 1.1.1 Non-text Content
           + elements.UnlabelledFormControls // SC 4.1.2 Name, Role, Value
           + (elements.HasPageTitle ? 0 : 1) // SC 2.4.2 Page Titled
           + (elements.HasPageLanguage ? 0 : 1); // SC 3.1.1 Language of Page

    public AuditScore CalculateScore(ParsedDom elements)
        => AuditScore.Perfect.ApplyPenalty((int)Math.Min(100L, (long)CountViolations(elements) * PenaltyPerViolation));
}

public class Wcag21ScoringPolicy : Wcag20ScoringPolicy
{
    protected override WcagVersion Version => WcagVersion.V21;

    public override int CountViolations(ParsedDom elements)
        => base.CountViolations(elements) + elements.ContactInputsWithoutAutocomplete; // SC 1.3.5 Identify Input Purpose
}

public sealed class Wcag22ScoringPolicy : Wcag21ScoringPolicy
{
    protected override WcagVersion Version => WcagVersion.V22;

    public override int CountViolations(ParsedDom elements)
        => base.CountViolations(elements) + elements.PasswordInputsBlockingManagers; // SC 3.3.8 Accessible Authentication
}
