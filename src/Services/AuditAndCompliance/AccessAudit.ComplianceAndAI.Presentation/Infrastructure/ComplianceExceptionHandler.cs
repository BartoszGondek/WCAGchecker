using System.Data.Common;
using AccessAudit.AuditAndCompliance.Application.Idempotency;
using AccessAudit.AuditAndCompliance.Domain.Exceptions;
using Microsoft.AspNetCore.Diagnostics;

namespace AccessAudit.AuditAndCompliance.Presentation.Infrastructure;

/// <summary>Maps exceptions to RFC 9457 responses; controllers and handlers contain no error mapping.</summary>
internal sealed class ComplianceExceptionHandler(ILogger<ComplianceExceptionHandler> logger) : IExceptionHandler
{
    private sealed record Mapping(int Status, string Code, string Title, int? RetryAfterSeconds = null);

    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        var mapping = Map(exception);
        if (mapping is null) return false;

        var detail = exception.Message;
        if (mapping.Status == StatusCodes.Status503ServiceUnavailable)
        {
            logger.LogError(exception, "The compliance database failed.");
            detail = "The compliance store is temporarily unavailable; retry safely with the same Idempotency-Key.";
        }

        var problem = Problems.Create(context, mapping.Status, mapping.Code, mapping.Title, detail);
        if (exception is InvalidWebsiteUrlException)
            problem.Extensions["errors"] = new Dictionary<string, string[]> { ["websiteUrl"] = [detail] };
        if (mapping.RetryAfterSeconds is { } seconds) context.Response.Headers.RetryAfter = seconds.ToString();
        context.Response.StatusCode = mapping.Status;
        await context.Response.WriteAsJsonAsync(problem, options: null, Problems.ContentType, cancellationToken);
        return true;
    }

    private static Mapping? Map(Exception exception) => exception switch
    {
        ComplianceReportNotFoundException e => new(404, e.Code, "Compliance report not found"),
        InvalidWebsiteUrlException e => new(400, e.Code, "Invalid website URL format"),
        UnsupportedWcagVersionException e => new(422, e.Code, "Unsupported WCAG version"),
        EmptyDomException e => new(422, e.Code, "Empty DOM snapshot violation"),
        InvalidAuditScoreException e => new(422, e.Code, "Invalid WCAG audit score"),
        DomainException e => new(422, e.Code, "Business rule violation"),
        IdempotencyInProgressException => new(409, "idempotency.request_in_progress", "Idempotent request already in progress", 2),
        IdempotencyPayloadMismatchException => new(422, "idempotency.payload_mismatch", "Idempotency key payload mismatch"),
        _ when exception.GetBaseException() is DbException || exception is DbException || exception.InnerException is DbException
            => new(503, "compliance.service_unavailable", "Compliance engine temporarily unavailable", 15),
        _ => null
    };
}
