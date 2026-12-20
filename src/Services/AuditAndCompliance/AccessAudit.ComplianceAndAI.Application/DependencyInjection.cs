using AccessAudit.AuditAndCompliance.Application.Abstractions;
using AccessAudit.AuditAndCompliance.Application.DTOs;
using AccessAudit.AuditAndCompliance.Application.Features.Compliance;
using AccessAudit.AuditAndCompliance.Domain.Policies;
using Microsoft.Extensions.DependencyInjection;

namespace AccessAudit.AuditAndCompliance.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IWcagScoringPolicy, Wcag20ScoringPolicy>();
        services.AddSingleton<IWcagScoringPolicy, Wcag21ScoringPolicy>();
        services.AddSingleton<IWcagScoringPolicy, Wcag22ScoringPolicy>();

        services.AddScoped<ICommandHandler<EvaluateAuditScopeCommand, ComplianceEvaluationResult>, EvaluateAuditScopeCommandHandler>();
        services.AddScoped<ICommandHandler<ReevaluateComplianceReportCommand, ComplianceReportDto>, ReevaluateComplianceReportCommandHandler>();
        services.AddScoped<IQueryHandler<GetComplianceReportQuery, ComplianceReportDto>, GetComplianceReportQueryHandler>();
        return services;
    }
}
