using AccessAudit.ProjectManagement.Application.DTOs;
using AccessAudit.ProjectManagement.Application.Repositories;
using AccessAudit.ProjectManagement.Domain.Aggregates;
using AccessAudit.ProjectManagement.Domain.Entities;
using AccessAudit.ProjectManagement.Domain.Exceptions;

namespace AccessAudit.ProjectManagement.Application.Features.Projects;

internal static class ProjectMappings
{
    public static ProjectDto ToDto(this Project project)
        => new(project.Id, project.WebsiteUrl, project.WcagVersion, project.CreatedAt, project.State.ToString());

    public static AuditScopeDto ToDto(this AuditScope scope)
        => new(scope.Id, scope.ProjectId, scope.Dom.Length, scope.ScreenshotReferences, scope.CapturedAt);

    /// <summary>Invariant PM-5: every project-scoped command requires an existing project.</summary>
    public static async Task<Project> GetRequiredAsync(this IProjectRepository projects, Guid projectId,
        CancellationToken cancellationToken)
        => await projects.GetByIdAsync(projectId, cancellationToken) ?? throw new ProjectNotFoundException(projectId);
}
