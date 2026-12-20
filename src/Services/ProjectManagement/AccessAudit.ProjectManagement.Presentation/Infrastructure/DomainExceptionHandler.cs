using System.Diagnostics;
using AccessAudit.ProjectManagement.Domain.Exceptions;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace AccessAudit.ProjectManagement.Presentation.Infrastructure;

/// <summary>Maps domain exceptions to RFC 9457 as defined in docs/architecture/rest-and-error-catalog.md.</summary>
public sealed class DomainExceptionHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not DomainException error) return false;

        var (status, title) = error switch
        {
            ProjectNotFoundException => (StatusCodes.Status404NotFound, "Project not found"),
            InvalidWebsiteUrlException => (StatusCodes.Status400BadRequest, "Invalid website URL format"),
            InvalidProjectIdException => (StatusCodes.Status400BadRequest, "Invalid project identifier"),
            UnsupportedWcagVersionException => (StatusCodes.Status422UnprocessableEntity, "Unsupported WCAG version"),
            EmptyDomException => (StatusCodes.Status422UnprocessableEntity, "Empty DOM snapshot violation"),
            InvalidProjectAuditTransitionException => (StatusCodes.Status422UnprocessableEntity, "Invalid project audit state transition"),
            _ => (StatusCodes.Status422UnprocessableEntity, "Business rule violation")
        };
        var problem = new ProblemDetails
        {
            Type = $"https://accessaudit.local/errors/{error.Code}",
            Status = status,
            Title = title,
            Detail = error.Message,
            Instance = context.Request.Path
        };
        problem.Extensions["errorCode"] = error.Code;
        problem.Extensions["traceId"] = Activity.Current?.Id ?? context.TraceIdentifier;
        switch (error)
        {
            case InvalidWebsiteUrlException e:
                problem.Extensions["attemptedUrl"] = e.AttemptedUrl;
                problem.Extensions["errors"] = new Dictionary<string, string[]> { ["websiteUrl"] = [e.Message] };
                break;
            case UnsupportedWcagVersionException e: problem.Extensions["attemptedVersion"] = e.AttemptedVersion; break;
            case EmptyDomException e: problem.Extensions["projectId"] = e.ProjectId; break;
            case ProjectNotFoundException e: problem.Extensions["projectId"] = e.ProjectId; break;
            case InvalidProjectIdException e:
                problem.Extensions["attemptedProjectId"] = e.AttemptedProjectId;
                problem.Extensions["errors"] = new Dictionary<string, string[]> { ["projectId"] = [e.Message] };
                break;
        }
        context.Response.StatusCode = status;
        await context.Response.WriteAsJsonAsync(problem, options: null,
            contentType: "application/problem+json", cancellationToken: cancellationToken);
        return true;
    }
}
