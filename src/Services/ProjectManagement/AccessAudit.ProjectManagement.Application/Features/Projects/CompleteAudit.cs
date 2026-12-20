using AccessAudit.ProjectManagement.Application.Abstractions;
using AccessAudit.ProjectManagement.Application.DTOs;
using AccessAudit.ProjectManagement.Application.Repositories;

namespace AccessAudit.ProjectManagement.Application.Features.Projects;

public sealed record CompleteAuditCommand(Guid ProjectId) : ICommand<ProjectDto>;

internal sealed class CompleteAuditCommandHandler(IProjectRepository projects)
    : ICommandHandler<CompleteAuditCommand, ProjectDto>
{
    public async Task<ProjectDto> HandleAsync(CompleteAuditCommand command, CancellationToken cancellationToken = default)
    {
        var project = await projects.GetRequiredAsync(command.ProjectId, cancellationToken);
        project.CompleteAudit();
        await projects.SaveAsync(project, cancellationToken);
        return project.ToDto();
    }
}
