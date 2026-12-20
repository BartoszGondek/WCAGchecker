using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AccessAudit.AuditAndCompliance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialCompliance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "auditandcompliance");

            migrationBuilder.CreateTable(
                name: "ComplianceReports",
                schema: "auditandcompliance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AuditScopeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WebsiteUrl = table.Column<string>(type: "nvarchar(2048)", maxLength: 2048, nullable: false),
                    DomSnapshot = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    WcagVersion = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    AuditScore = table.Column<int>(type: "int", nullable: false),
                    ViolationCount = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    LastReevaluationReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ScreenshotReferences = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ComplianceReports", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "IdempotentRequests",
                schema: "auditandcompliance",
                columns: table => new
                {
                    IdempotencyKey = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EndpointRoute = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    RequestPayloadHash = table.Column<string>(type: "char(64)", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    ResponseStatusCode = table.Column<int>(type: "int", nullable: true),
                    ResponseContentType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ResponseLocation = table.Column<string>(type: "nvarchar(2048)", maxLength: 2048, nullable: true),
                    ResponseBody = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CompletedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ExpiresAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IdempotentRequests", x => new { x.IdempotencyKey, x.EndpointRoute });
                    table.CheckConstraint("CK_IdempotentRequests_Status", "[Status] IN ('InProgress', 'Completed')");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ComplianceReports_ProjectId",
                schema: "auditandcompliance",
                table: "ComplianceReports",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_IdempotentRequests_ExpiresAtUtc",
                schema: "auditandcompliance",
                table: "IdempotentRequests",
                column: "ExpiresAtUtc");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ComplianceReports",
                schema: "auditandcompliance");

            migrationBuilder.DropTable(
                name: "IdempotentRequests",
                schema: "auditandcompliance");
        }
    }
}
