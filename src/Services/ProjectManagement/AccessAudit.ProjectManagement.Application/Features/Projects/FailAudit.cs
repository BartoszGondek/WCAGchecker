using AccessAudit.ProjectManagement.Application.Abstractions;
using AccessAudit.ProjectManagement.Application.DTOs;
using AccessAudit.ProjectManagement.Application.Repositories;

namespace AccessAudit.ProjectManagement.Application.Features.Projects;

public sealed record FailAuditCommand(Guid ProjectId) : ICommand<ProjectDto>;

internal sealed class FailAuditCommandHandler(IProjectRepository projects)
    : ICommandHandler<FailAuditCommand, ProjectDto>
{
    public async Task<ProjectDto> HandleAsync(FailAuditCommand command, CancellationToken cancellationToken = default)
    {
        var project = await projects.GetRequiredAsync(command.ProjectId, cancellationToken);
        project.FailAudit();
        await projects.SaveAsync(project, cancellationToken);
        return project.ToDto();
    }
}
