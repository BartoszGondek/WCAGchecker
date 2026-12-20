namespace AccessAudit.AuditAndCompliance.Domain.Exceptions;

public sealed class ComplianceReportNotFoundException(Guid complianceReportId)
    : DomainException("compliance.report_not_found", $"ComplianceReport '{complianceReportId}' was not found.");
