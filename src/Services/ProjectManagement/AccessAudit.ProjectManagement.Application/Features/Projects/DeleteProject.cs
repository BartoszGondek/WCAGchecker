using AccessAudit.ProjectManagement.Application.Abstractions;
using AccessAudit.ProjectManagement.Application.Repositories;

namespace AccessAudit.ProjectManagement.Application.Features.Projects;

/// <summary>Deletes the project with its scopes and returns the deleted identifier.</summary>
public sealed record DeleteProjectCommand(Guid ProjectId) : ICommand<Guid>;

internal sealed class DeleteProjectCommandHandler(IProjectRepository projects)
    : ICommandHandler<DeleteProjectCommand, Guid>
{
    public async Task<Guid> HandleAsync(DeleteProjectCommand command, CancellationToken cancellationToken = default)
    {
        // The specification defines one deletion precondition: the project must exist (PM-5).
        var project = await projects.GetRequiredAsync(command.ProjectId, cancellationToken);
        await projects.DeleteAsync(project, cancellationToken);
        return project.Id;
    }
}
