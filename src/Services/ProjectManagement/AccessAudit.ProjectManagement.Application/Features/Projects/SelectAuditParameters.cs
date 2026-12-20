using AccessAudit.ProjectManagement.Application.Abstractions;
using AccessAudit.ProjectManagement.Application.DTOs;
using AccessAudit.ProjectManagement.Application.Repositories;

namespace AccessAudit.ProjectManagement.Application.Features.Projects;

public sealed record SelectAuditParametersCommand(Guid ProjectId, string? WcagVersion) : ICommand<ProjectDto>;

internal sealed class SelectAuditParametersCommandHandler(IProjectRepository projects)
    : ICommandHandler<SelectAuditParametersCommand, ProjectDto>
{
    public async Task<ProjectDto> HandleAsync(SelectAuditParametersCommand command,
        CancellationToken cancellationToken = default)
    {
        var project = await projects.GetRequiredAsync(command.ProjectId, cancellationToken);
        project.SelectAuditParameters(command.WcagVersion);
        await projects.SaveAsync(project, cancellationToken);
        return project.ToDto();
    }
}
