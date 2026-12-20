using AccessAudit.ProjectManagement.Application.Abstractions;
using AccessAudit.ProjectManagement.Application.DTOs;
using AccessAudit.ProjectManagement.Application.Repositories;
using AccessAudit.ProjectManagement.Domain.Exceptions;

namespace AccessAudit.ProjectManagement.Application.Features.Projects;

public sealed record GetProjectByIdQuery(Guid ProjectId) : IQuery<ProjectDto?>;

internal sealed class GetProjectByIdQueryHandler(IProjectRepository projects)
    : IQueryHandler<GetProjectByIdQuery, ProjectDto?>
{
    public async Task<ProjectDto?> HandleAsync(GetProjectByIdQuery query, CancellationToken cancellationToken = default)
        => (await projects.GetByIdReadOnlyAsync(query.ProjectId, cancellationToken))?.ToDto();
}

public sealed record GetAllProjectsQuery : IQuery<IReadOnlyCollection<ProjectDto>>;

internal sealed class GetAllProjectsQueryHandler(IProjectRepository projects)
    : IQueryHandler<GetAllProjectsQuery, IReadOnlyCollection<ProjectDto>>
{
    public async Task<IReadOnlyCollection<ProjectDto>> HandleAsync(GetAllProjectsQuery query,
        CancellationToken cancellationToken = default)
        => Array.AsReadOnly((await projects.GetAllReadOnlyAsync(cancellationToken)).Select(p => p.ToDto()).ToArray());
}

public sealed record GetAuditScopeByIdQuery(Guid ProjectId, Guid ScopeId) : IQuery<AuditScopeDto?>;

internal sealed class GetAuditScopeByIdQueryHandler(IProjectRepository projects)
    : IQueryHandler<GetAuditScopeByIdQuery, AuditScopeDto?>
{
    public async Task<AuditScopeDto?> HandleAsync(GetAuditScopeByIdQuery query,
        CancellationToken cancellationToken = default)
    {
        var project = await projects.GetByIdReadOnlyAsync(query.ProjectId, cancellationToken);
        return project?.Scopes.FirstOrDefault(s => s.Id == query.ScopeId)?.ToDto();
    }
}

public sealed record GetProjectDashboardQuery(Guid ProjectId) : IQuery<InteractiveIssueDashboardDto>;

internal sealed class GetProjectDashboardQueryHandler(IProjectRepository projects)
    : IQueryHandler<GetProjectDashboardQuery, InteractiveIssueDashboardDto>
{
    public async Task<InteractiveIssueDashboardDto> HandleAsync(GetProjectDashboardQuery query,
        CancellationToken cancellationToken = default)
    {
        var project = await projects.GetByIdReadOnlyAsync(query.ProjectId, cancellationToken)
            ?? throw new ProjectNotFoundException(query.ProjectId);
        return new(project.ToDto(),
            Array.AsReadOnly(project.Scopes.OrderBy(s => s.CapturedAt).Select(s => s.ToDto()).ToArray()));
    }
}
