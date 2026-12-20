using System.Text.Json.Serialization;
using AccessAudit.AuditAndCompliance.Application;
using AccessAudit.AuditAndCompliance.Infrastructure;
using AccessAudit.AuditAndCompliance.Presentation.Infrastructure;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services
    .AddControllers(options => options.ModelMetadataDetailsProviders.Add(new SystemTextJsonValidationMetadataProvider()))
    .ConfigureApiBehaviorOptions(options => options.InvalidModelStateResponseFactory = Problems.FromModelState)
    // The contract declares enums as strings ("Completed"), never as numbers.
    .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ComplianceExceptionHandler>();
builder.Services.AddHealthChecks();
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddScoped<IdempotentRequestExecutor>();

var app = builder.Build();

app.UseExceptionHandler();
if (app.Environment.IsDevelopment())
{
    await app.Services.ApplyComplianceMigrationsAsync();
    app.MapOpenApi(); // /openapi/v1.json
    app.MapScalarApiReference(); // /scalar/v1
}

app.MapHealthChecks("/health/live");
app.MapControllers();
app.MapGet("/", () => Results.Ok(new { service = "AccessAudit.AuditAndCompliance", status = "Running", docs = "/scalar/v1" }))
    .ExcludeFromDescription();

app.Run();

// Lets AccessAudit.AuditAndCompliance.IntegrationTests start the host with WebApplicationFactory<Program>.
public partial class Program;
