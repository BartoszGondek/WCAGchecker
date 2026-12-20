using AccessAudit.ProjectManagement.Application.Abstractions;
using AccessAudit.ProjectManagement.Application.DTOs;
using AccessAudit.ProjectManagement.Application.Repositories;
using AccessAudit.ProjectManagement.Domain.Aggregates;

namespace AccessAudit.ProjectManagement.Application.Features.Projects;

public sealed record RegisterWebsiteCommand(string? WebsiteUrl) : ICommand<ProjectDto>;

internal sealed class RegisterWebsiteCommandHandler(IProjectRepository projects)
    : ICommandHandler<RegisterWebsiteCommand, ProjectDto>
{
    public async Task<ProjectDto> HandleAsync(RegisterWebsiteCommand command, CancellationToken cancellationToken = default)
    {
        var project = new Project(command.WebsiteUrl);
        await projects.SaveAsync(project, cancellationToken);
        return project.ToDto();
    }
}
