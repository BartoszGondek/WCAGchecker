using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace AccessAudit.AuditAndCompliance.Presentation.Infrastructure;

/// <summary>Builds the single RFC 9457 error shape described in docs/architecture/rest-and-error-catalog.md.</summary>
internal static class Problems
{
    public const string ContentType = "application/problem+json";

    public static ProblemDetails Create(HttpContext context, int status, string errorCode, string title, string detail)
    {
        var problem = new ProblemDetails
        {
            Type = $"https://accessaudit.local/errors/{errorCode}",
            Title = title,
            Status = status,
            Detail = detail,
            Instance = context.Request.Path
        };
        problem.Extensions["errorCode"] = errorCode;
        problem.Extensions["traceId"] = Activity.Current?.Id ?? context.TraceIdentifier;
        return problem;
    }

    /// <summary>Replaces ASP.NET Core's default response for model binding and validation failures.</summary>
    public static IActionResult FromModelState(ActionContext context)
    {
        var errors = context.ModelState.Where(e => e.Value?.Errors.Count > 0).ToDictionary(
            e => e.Key.StartsWith("$.", StringComparison.Ordinal) ? e.Key[2..] : e.Key,
            e => e.Value!.Errors.Select(x => x.ErrorMessage).ToArray());
        if (errors.Count > 1) errors.Remove("request"); // Side effect of unreadable JSON; the real cause has its own key.

        var problem = errors.ContainsKey("complianceReportId")
            ? Create(context.HttpContext, StatusCodes.Status400BadRequest, "compliance.invalid_report_id",
                "Invalid compliance report identifier", "Path parameter complianceReportId must be a valid UUID.")
            : Create(context.HttpContext, StatusCodes.Status400BadRequest, "validation.contract_violation",
                "Input contract validation error",
                "One or more request fields do not meet the constraints of the OpenAPI 3.1 specification.");
        problem.Extensions["errors"] = errors;
        return new BadRequestObjectResult(problem) { ContentTypes = { ContentType } };
    }
}
