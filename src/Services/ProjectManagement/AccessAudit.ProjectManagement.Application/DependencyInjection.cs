using AccessAudit.ProjectManagement.Application.Abstractions;
using AccessAudit.ProjectManagement.Application.DTOs;
using AccessAudit.ProjectManagement.Application.Features.Projects;
using Microsoft.Extensions.DependencyInjection;

namespace AccessAudit.ProjectManagement.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<ICommandHandler<RegisterWebsiteCommand, ProjectDto>, RegisterWebsiteCommandHandler>();
        services.AddScoped<ICommandHandler<SelectAuditParametersCommand, ProjectDto>, SelectAuditParametersCommandHandler>();
        services.AddScoped<ICommandHandler<ExtractDomAndCaptureScreenshotsCommand, AuditScopeDto>,
            ExtractDomAndCaptureScreenshotsCommandHandler>();
        services.AddScoped<ICommandHandler<CompleteAuditCommand, ProjectDto>, CompleteAuditCommandHandler>();
        services.AddScoped<ICommandHandler<FailAuditCommand, ProjectDto>, FailAuditCommandHandler>();
        services.AddScoped<ICommandHandler<DeleteProjectCommand, Guid>, DeleteProjectCommandHandler>();

        services.AddScoped<IQueryHandler<GetProjectByIdQuery, ProjectDto?>, GetProjectByIdQueryHandler>();
        services.AddScoped<IQueryHandler<GetAllProjectsQuery, IReadOnlyCollection<ProjectDto>>, GetAllProjectsQueryHandler>();
        services.AddScoped<IQueryHandler<GetAuditScopeByIdQuery, AuditScopeDto?>, GetAuditScopeByIdQueryHandler>();
        services.AddScoped<IQueryHandler<GetProjectDashboardQuery, InteractiveIssueDashboardDto>, GetProjectDashboardQueryHandler>();
        return services;
    }
}
