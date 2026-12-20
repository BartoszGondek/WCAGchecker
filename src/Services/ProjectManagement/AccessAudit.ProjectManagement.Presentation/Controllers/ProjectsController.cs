using AccessAudit.ProjectManagement.Application.Abstractions;
using AccessAudit.ProjectManagement.Application.DTOs;
using AccessAudit.ProjectManagement.Application.Features.Projects;
using AccessAudit.ProjectManagement.Domain.Exceptions;
using AccessAudit.ProjectManagement.Presentation.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace AccessAudit.ProjectManagement.Presentation.Controllers;

/// <summary>Thin HTTP adapter: each action receives its CQRS handler from DI and delegates to it.</summary>
[ApiController]
[Route("api/projects")]
public sealed class ProjectsController : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyCollection<ProjectDto>>> GetProjects(
        [FromServices] IQueryHandler<GetAllProjectsQuery, IReadOnlyCollection<ProjectDto>> handler,
        CancellationToken cancellationToken)
        => Ok(await handler.HandleAsync(new GetAllProjectsQuery(), cancellationToken));

    [HttpGet("{projectId:guid}")]
    public async Task<ActionResult<ProjectDto>> GetProject(Guid projectId,
        [FromServices] IQueryHandler<GetProjectByIdQuery, ProjectDto?> handler, CancellationToken cancellationToken)
    {
        var dto = await handler.HandleAsync(new GetProjectByIdQuery(projectId), cancellationToken);
        return Ok(dto ?? throw new ProjectNotFoundException(projectId));
    }

    [HttpPost]
    public async Task<ActionResult<ProjectDto>> RegisterWebsite(RegisterWebsiteRequest request,
        [FromServices] ICommandHandler<RegisterWebsiteCommand, ProjectDto> handler, CancellationToken cancellationToken)
    {
        var dto = await handler.HandleAsync(new RegisterWebsiteCommand(request.WebsiteUrl), cancellationToken);
        return CreatedAtAction(nameof(GetProject), new { projectId = dto.Id }, dto);
    }

    [HttpPut("{projectId:guid}/audit-parameters")]
    public async Task<ActionResult<ProjectDto>> SelectAuditParameters(Guid projectId, SelectAuditParametersRequest request,
        [FromServices] ICommandHandler<SelectAuditParametersCommand, ProjectDto> handler, CancellationToken cancellationToken)
        => Ok(await handler.HandleAsync(new SelectAuditParametersCommand(projectId, request.WcagVersion), cancellationToken));

    [HttpPost("{projectId:guid}/captures")]
    public async Task<ActionResult<AuditScopeDto>> ExtractDomAndCaptureScreenshots(Guid projectId,
        ExtractDomAndCaptureScreenshotsRequest request,
        [FromServices] ICommandHandler<ExtractDomAndCaptureScreenshotsCommand, AuditScopeDto> handler,
        CancellationToken cancellationToken)
    {
        var dto = await handler.HandleAsync(
            new ExtractDomAndCaptureScreenshotsCommand(projectId, request.Dom, request.ScreenshotReferences), cancellationToken);
        return CreatedAtAction(nameof(GetScope), new { projectId, scopeId = dto.Id }, dto);
    }

    [HttpPost("{projectId:guid}/complete")]
    public async Task<ActionResult<ProjectDto>> CompleteAudit(Guid projectId,
        [FromServices] ICommandHandler<CompleteAuditCommand, ProjectDto> handler, CancellationToken cancellationToken)
        => Ok(await handler.HandleAsync(new CompleteAuditCommand(projectId), cancellationToken));

    [HttpPost("{projectId:guid}/fail")]
    public async Task<ActionResult<ProjectDto>> FailAudit(Guid projectId,
        [FromServices] ICommandHandler<FailAuditCommand, ProjectDto> handler, CancellationToken cancellationToken)
        => Ok(await handler.HandleAsync(new FailAuditCommand(projectId), cancellationToken));

    [HttpDelete("{projectId:guid}")]
    public async Task<IActionResult> DeleteProject(Guid projectId,
        [FromServices] ICommandHandler<DeleteProjectCommand, Guid> handler, CancellationToken cancellationToken)
    {
        await handler.HandleAsync(new DeleteProjectCommand(projectId), cancellationToken);
        return NoContent();
    }

    [HttpGet("{projectId:guid}/scopes/{scopeId:guid}")]
    public async Task<ActionResult<AuditScopeDto>> GetScope(Guid projectId, Guid scopeId,
        [FromServices] IQueryHandler<GetAuditScopeByIdQuery, AuditScopeDto?> handler, CancellationToken cancellationToken)
    {
        var dto = await handler.HandleAsync(new GetAuditScopeByIdQuery(projectId, scopeId), cancellationToken);
        return dto is null ? NotFound() : Ok(dto);
    }

    [HttpGet("{projectId:guid}/dashboard")]
    public async Task<ActionResult<InteractiveIssueDashboardDto>> GetDashboard(Guid projectId,
        [FromServices] IQueryHandler<GetProjectDashboardQuery, InteractiveIssueDashboardDto> handler,
        CancellationToken cancellationToken)
        => Ok(await handler.HandleAsync(new GetProjectDashboardQuery(projectId), cancellationToken));
}
