using AccessAudit.ProjectManagement.Application.Abstractions;
using AccessAudit.ProjectManagement.Application.DTOs;
using AccessAudit.ProjectManagement.Application.Repositories;

namespace AccessAudit.ProjectManagement.Application.Features.Projects;

public sealed record ExtractDomAndCaptureScreenshotsCommand(Guid ProjectId, string? Dom,
    IReadOnlyCollection<string>? ScreenshotReferences) : ICommand<AuditScopeDto>;

internal sealed class ExtractDomAndCaptureScreenshotsCommandHandler(IProjectRepository projects)
    : ICommandHandler<ExtractDomAndCaptureScreenshotsCommand, AuditScopeDto>
{
    public async Task<AuditScopeDto> HandleAsync(ExtractDomAndCaptureScreenshotsCommand command,
        CancellationToken cancellationToken = default)
    {
        var project = await projects.GetRequiredAsync(command.ProjectId, cancellationToken);
        project.AddAuditScope(command.Dom, command.ScreenshotReferences);
        project.ExtractDom();

        // One SaveChanges: the new scope and the DomExtracted state are committed together.
        await projects.SaveAsync(project, cancellationToken);
        return project.Scopes.Last().ToDto();
    }
}
