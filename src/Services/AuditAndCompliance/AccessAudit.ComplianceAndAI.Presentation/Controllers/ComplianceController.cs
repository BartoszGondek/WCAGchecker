using System.ComponentModel.DataAnnotations;
using AccessAudit.AuditAndCompliance.Application.Abstractions;
using AccessAudit.AuditAndCompliance.Application.DTOs;
using AccessAudit.AuditAndCompliance.Application.Features.Compliance;
using AccessAudit.AuditAndCompliance.Application.Ports;
using AccessAudit.AuditAndCompliance.Presentation.Contracts;
using AccessAudit.AuditAndCompliance.Presentation.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace AccessAudit.AuditAndCompliance.Presentation.Controllers;

/// <summary>Operations of docs/contracts/openapi-audit-and-compliance.yaml; route names equal operationId.</summary>
[ApiController]
[Route("api/v1")]
[Tags("Compliance")]
public sealed class ComplianceController : ControllerBase
{
    [HttpPost("compliance-evaluations", Name = "evaluateAuditScope")]
    [ProducesResponseType<ComplianceEvaluationResult>(StatusCodes.Status201Created, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, Problems.ContentType)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, Problems.ContentType)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, Problems.ContentType)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable, Problems.ContentType)]
    public Task<IActionResult> EvaluateAuditScope(
        [FromHeader(Name = "Idempotency-Key"), Required, NonEmptyGuid] Guid? idempotencyKey,
        EvaluateAuditScopeRequest request,
        [FromServices] IdempotentRequestExecutor idempotency,
        [FromServices] ICommandHandler<EvaluateAuditScopeCommand, ComplianceEvaluationResult> handler,
        CancellationToken cancellationToken)
        => idempotency.ExecuteAsync(HttpContext, idempotencyKey!.Value, request, StatusCodes.Status201Created,
            () => handler.HandleAsync(new EvaluateAuditScopeCommand(request.ProjectId!.Value, request.AuditScopeId!.Value,
                request.WebsiteUrl!, request.WcagVersion!, request.DomSnapshot!, request.ScreenshotReferences!), cancellationToken),
            result => $"/api/v1/compliance-reports/{result.ComplianceReportId:D}", cancellationToken);

    [HttpGet("compliance-reports/{complianceReportId}", Name = "getComplianceReport")]
    [ProducesResponseType<ComplianceReportDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, Problems.ContentType)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, Problems.ContentType)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable, Problems.ContentType)]
    public async Task<ActionResult<ComplianceReportDto>> GetComplianceReport(Guid complianceReportId,
        [FromServices] IQueryHandler<GetComplianceReportQuery, ComplianceReportDto> handler,
        CancellationToken cancellationToken)
        => Ok(await handler.HandleAsync(new GetComplianceReportQuery(complianceReportId), cancellationToken));

    [HttpPost("compliance-reports/{complianceReportId}/re-evaluations", Name = "reevaluateComplianceReport")]
    [ProducesResponseType<ComplianceReportDto>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, Problems.ContentType)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, Problems.ContentType)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, Problems.ContentType)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, Problems.ContentType)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable, Problems.ContentType)]
    public async Task<IActionResult> ReevaluateComplianceReport(Guid complianceReportId,
        [FromHeader(Name = "Idempotency-Key"), Required, NonEmptyGuid] Guid? idempotencyKey,
        ReevaluateComplianceReportRequest request,
        [FromServices] IdempotentRequestExecutor idempotency,
        [FromServices] ICommandHandler<ReevaluateComplianceReportCommand, ComplianceReportDto> handler,
        [FromServices] IComplianceReportCache cache,
        CancellationToken cancellationToken)
    {
        var response = await idempotency.ExecuteAsync(HttpContext, idempotencyKey!.Value, request, StatusCodes.Status200OK,
            () => handler.HandleAsync(new ReevaluateComplianceReportCommand(complianceReportId,
                request.TargetWcagVersion!, request.Reason!), cancellationToken),
            _ => null, cancellationToken);
        // Only after the commit: an earlier removal would let a parallel GET cache the old report again.
        await cache.RemoveAsync(complianceReportId, CancellationToken.None);
        return response;
    }
}
