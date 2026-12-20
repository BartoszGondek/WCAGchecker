using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace AccessAudit.AuditAndCompliance.Presentation.Contracts;

// Constraints mirror components.schemas in docs/contracts/openapi-audit-and-compliance.yaml.
// WcagVersion stays a string: the contract maps an unsupported version to 422 (domain rule), not to 400.

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record EvaluateAuditScopeRequest
{
    [Required, NonEmptyGuid]
    public Guid? ProjectId { get; init; }

    [Required, NonEmptyGuid]
    public Guid? AuditScopeId { get; init; }

    [Required, StringLength(2048, MinimumLength = 10)]
    [RegularExpression(@"^https?://[^\s/$.?#][^\s]*$",
        ErrorMessage = "Website URL must be an absolute HTTP or HTTPS address.")]
    public string? WebsiteUrl { get; init; }

    [Required]
    public string? WcagVersion { get; init; }

    [Required(AllowEmptyStrings = true), StringLength(5_000_000, MinimumLength = 1)]
    public string? DomSnapshot { get; init; }

    [Required, MaxLength(50), ItemLength(1, 512)]
    public string[]? ScreenshotReferences { get; init; }

    /// <summary>Guidance for the AI remediation provider. Accepted but unused until a provider is integrated.</summary>
    [StringLength(500)]
    public string? RemediationNote { get; init; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ReevaluateComplianceReportRequest
{
    [Required]
    public string? TargetWcagVersion { get; init; }

    [Required, StringLength(500, MinimumLength = 3)]
    public string? Reason { get; init; }

    /// <inheritdoc cref="EvaluateAuditScopeRequest.RemediationNote"/>
    [StringLength(500)]
    public string? RemediationNote { get; init; }
}

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
public sealed class NonEmptyGuidAttribute() : ValidationAttribute("The {0} field must be a non-empty UUID.")
{
    public override bool IsValid(object? value) => value is not Guid id || id != Guid.Empty;
}

[AttributeUsage(AttributeTargets.Property)]
public sealed class ItemLengthAttribute(int minimum, int maximum)
    : ValidationAttribute($"Every item of {{0}} must have between {minimum} and {maximum} characters.")
{
    public override bool IsValid(object? value) => value is not IEnumerable<string?> items
        || items.All(i => i is not null && i.Length >= minimum && i.Length <= maximum);
}
