# AccessAudit — Lab 4: Architectural Fitness Functions and Contract Policy

## Scope and Traceability

This specification extends AccessAudit's Lab 2 and Lab 3 architectural artifacts:

- Lab 2 Value Objects & IDs: `docs/architecture/aggregates-and-invariants.md`
- Lab 2 Lifecycle & Invariants: `docs/architecture/stateDiagram-ProjectAudit.md`
- Lab 3 Subdomains, Context Map & ACL: `docs/architecture/context-map.md`
- Lab 4 Contract-First OpenAPI 3.1 Specification: `docs/contracts/openapi-audit-and-compliance.yaml`

### Actual Repository Structure (`AccessAudit.sln`)

| Service Root (`src/Services/*`) | Compiled Assemblies / Namespaces | SQL Schema Owner | Current Implementation Status |
|---|---|---|---|
| `src/Services/ProjectManagement` | `AccessAudit.ProjectManagement.Domain`, `.Application`, `.Infrastructure`, `.Presentation` | `projectmanagement` *(enforced in `ProjectManagementDbContext`)* | Implemented (EF Core, Migrations, 37 unit tests) |
| `src/Services/AuditAndCompliance` | `AccessAudit.AuditAndCompliance.Domain`, `.Application`, `.Infrastructure`, `.Presentation` | `auditandcompliance` | Implemented in Lab 6 (3 of 4 contract operations, EF Core, Redis, idempotency, integration tests) *(note: physical subfolders currently retain legacy `AccessAudit.ComplianceAndAI.*` names while `.csproj` and assembly names are `AccessAudit.AuditAndCompliance.*`)* |
| `src/Services/AccountAndBilling` | `AccessAudit.AccountAndBilling.Domain`, `.Application`, `.Infrastructure` (with `.Acl`), `.Presentation` | `accountandbilling` | Domain aggregate `Subscription` & `CardDeclinedException` implemented; payment gateway ACL implemented in Lab 5; no persistence or endpoints yet *(note: physical subfolders currently retain legacy `AccessAudit.AuditEngine.*` names while `.csproj` and assembly names are `AccessAudit.AccountAndBilling.*`)* |

> **Discovery note for automated guard tests (`CleanArchitectureGuardTests`):** Discover service assemblies from `AccessAudit.sln` project/assembly names (`AccessAudit.<Service>.<Layer>`), not from legacy subfolder prefixes.

---

## Stage 1 — Static Guards for Layer Purity and Domain Encapsulation (`FF-01` .. `FF-04`)

| ID | Guard name | Scope (Layer / Namespace) | Verifiable rule (Technical predicate) | What AI / developer mistake does it stop? | Verification tool |
|---|---|---|---|---|---|
| **FF-01** | **Technology purity of the `Domain` layer** | `AccessAudit.ProjectManagement.Domain`, `AccessAudit.AuditAndCompliance.Domain`, `AccessAudit.AccountAndBilling.Domain` | Zero direct or transitive assembly/package references or compiled type dependencies (including attributes and generic arguments) to `AccessAudit.*.Application`, `AccessAudit.*.Infrastructure`, `AccessAudit.*.Presentation`, ORM packages (`Microsoft.EntityFrameworkCore`, `Dapper`, `NHibernate`), Web frameworks (`Microsoft.AspNetCore.*`), HTTP clients (`System.Net.Http`, `RestSharp`), message brokers (`MassTransit`, `RabbitMQ.Client`, `Confluent.Kafka`), or external vendor SDKs (`Stripe`, `OpenAI`, `Azure.AI.*`). | Adding `[Table]`/`[Column]` EF Core attributes to `Project` or `AuditScope`, injecting `HttpClient` into `Subscription`, or importing an AI SDK into `ComplianceReport`. | `NetArchTest.Rules` + MSBuild `.csproj` dependency graph check + reflection (`CleanArchitectureGuardTests`) |
| **FF-02** | **Encapsulation of invariants in aggregates and Value Objects** | `AccessAudit.ProjectManagement.Domain`: `Project`, `AuditScope`, `WebsiteUrl`, `WcagVersion`, `ProjectId`, `AuditScopeId`; `AccessAudit.AuditAndCompliance.Domain`: `ComplianceReport`, `AuditScore`, `ComplianceReportId`, `WcagVersion`; `AccessAudit.AccountAndBilling.Domain`: `Subscription`, `MoneyAmount`, `SubscriptionId` | Every entity, aggregate root, and Value Object in `*.Domain` must have zero `public set` (including `public init` on mutable aggregates) and zero `public` mutable instance fields (`!field.IsInitOnly && !field.IsLiteral`). Collection properties (`Project.Scopes`, `Project.DomainEvents`, `AuditScope.ScreenshotReferences`, `AuditScope.DomainEvents`) must be exposed as read-only abstractions (`IReadOnlyCollection<T>` / `IReadOnlyList<T>`), never `List<T>` or `ICollection<T>`. Protects Lab 2 invariants: `Project` valid HTTP/HTTPS `WebsiteUrl` (`InvalidWebsiteUrlException`), supported `WcagVersion` `"2.0"\|"2.1"\|"2.2"` (`UnsupportedWcagVersionException`), lifecycle transitions `Registered → DomExtracted → AuditCompleted \| AuditFailed` (`InvalidProjectAuditTransitionException`), `AuditScope` non-empty DOM (`EmptyDomException`) & non-empty `ProjectId` (`InvalidProjectIdException`), `AuditScore` `0..100` (`InvalidAuditScoreException`), `MoneyAmount` `>= 0` & 3-letter ISO currency (`InvalidCurrencyException`, `CurrencyMismatchException`), and `Subscription` inactive on declined payment (`CardDeclinedException`). | Bypassing domain guards via `project.State = ProjectAuditState.AuditCompleted`, `project.Version = new("3.0")`, `subscription.IsActive = true`, `auditScope.Dom = ""`, or calling `project.Scopes.Add(...)` from Application/Presentation. | xUnit reflection tests + domain invariant unit tests (`CleanArchitectureGuardTests` + `AccessAudit.*.Domain.Tests`) |
| **FF-03** | **Isolation of the `Application` layer and CQRS encapsulation** | `AccessAudit.ProjectManagement.Application`, `AccessAudit.AuditAndCompliance.Application`, `AccessAudit.AccountAndBilling.Application` (including target CQRS handlers: `RegisterWebsiteCommandHandler`, `SelectAuditParametersCommandHandler`, `ExtractDomCommandHandler`, `CompleteAuditCommandHandler`, `FailAuditCommandHandler`, `GetProjectDashboardQueryHandler`, `EvaluateAuditScopeCommandHandler`, `GetComplianceReportQueryHandler`, `ReevaluateComplianceReportCommandHandler`, `ProcessSubscriptionPaymentCommandHandler`) | Zero project or compiled type references from any `AccessAudit.<Service>.Application` assembly to any `*.Infrastructure` or `*.Presentation` assembly. Every concrete class whose name ends with `CommandHandler` or `QueryHandler` must be `internal sealed` (`!type.IsPublic && !type.IsNestedPublic && type.IsSealed`); nested handler types are forbidden. Presentation controllers depend only on public Application input ports/interfaces (`IProjectManagementService` or CQRS mediator/port interfaces), never concrete handler or repository implementations. *(Migration note: `ProjectManagementService` is currently `public sealed` for Lab 4 EF persistence and will be replaced by `internal sealed` `*CommandHandler`/`*QueryHandler` classes in ANC Lab 5–6.)* | Importing `ProjectManagementDbContext` or `SqlProjectRepository` directly inside `Application`, referencing `ProjectsController` DTOs (`RegisterWebsiteRequest`) from Application, or making a `*CommandHandler` public and inheritable so callers bypass authorization/validation. | `NetArchTest.Rules` + reflection (`CleanArchitectureGuardTests`) + MSBuild graph check |
| **FF-04** | **Tightness of the Anti-Corruption Layer boundary (Lab 3)** | `AccessAudit.AccountAndBilling.Infrastructure.Acl` (`PaymentGatewayAcl`, `PaymentGatewayTranslator`, `HttpPaymentGatewayAdapter`, `GatewayChargeRequestDto`, `GatewayChargeResponseDto`, `GatewayErrorDto`) and `AccessAudit.AccountAndBilling.Application.Ports` (`IPaymentGatewayPort`) | Every foreign integration DTO (`Gateway*Dto` / `*Dto` in `*.Infrastructure.Acl`), translator (`PaymentGatewayTranslator`), ACL facade (`PaymentGatewayAcl`), and HTTP adapter (`HttpPaymentGatewayAdapter`) must be `internal` (`!type.IsPublic && !type.IsNestedPublic`). Zero references from `AccessAudit.AccountAndBilling.Domain` or `AccessAudit.AccountAndBilling.Application` to `*.Infrastructure.Acl` or any foreign DTO type across method parameters, return types, generic arguments, fields, properties, attributes, or exception types. `IPaymentGatewayPort` signatures use exclusively domain types (`SubscriptionId`, `MoneyAmount`, `PaymentToken`, `GatewayTransactionId`, `PaymentAuthorizationResult`, `PaymentRefundResult`). | Leaking `GatewayChargeResponseDto`, `TX_AMT_CENTS`, or ISO-8583 `PG_ERR_CODE` into `IPaymentGatewayPort` or `Subscription.ProcessPayment`, or exposing `HttpPaymentGatewayAdapter` publicly so controllers bypass `PaymentGatewayAcl`. | `NetArchTest.Rules` + reflection / Mono.Cecil (`CleanArchitectureGuardTests`) |

---

## Stage 2 — Microservice Autonomy Guards and Dynamic Fitness Functions (`FF-05` .. `FF-07`)

### 2.1 Static Microservice Isolation Guard (`FF-05`)

| ID | Guard name | Scope (Layer / Namespace) | Verifiable rule (Technical predicate) | What AI / developer mistake does it stop? | Verification tool |
|---|---|---|---|---|---|
| **FF-05** | **Isolation between microservices in code and in the database** | All three microservice roots under `src/Services/*`: `src/Services/ProjectManagement` (`AccessAudit.ProjectManagement.*`), `src/Services/AuditAndCompliance` (`AccessAudit.AuditAndCompliance.*`), `src/Services/AccountAndBilling` (`AccessAudit.AccountAndBilling.*`); SQL schemas `projectmanagement`, `auditandcompliance`, `accountandbilling` | **Code isolation:** For every ordered pair of distinct services `(A, B)`, zero `.csproj` `<ProjectReference>` links, zero `using AccessAudit.<B>.*` directives, and zero compiled IL type references from any assembly of service `A` to any assembly or namespace of service `B` (no shared domain binaries). **Database isolation:** Each service writes and reads exclusively inside its own SQL schema (`projectmanagement`, `auditandcompliance`, `accountandbilling`). Zero shared tables, zero cross-schema `FOREIGN KEY` constraints, zero cross-schema `JOIN`s, views, synonyms, or stored procedures. Cross-service integration occurs strictly via versioned HTTP contracts (`docs/contracts/openapi-audit-and-compliance.yaml`) or integration events using service-local DTOs. | Adding a `<ProjectReference>` from `AccessAudit.ProjectManagement.Application` to `AccessAudit.AuditAndCompliance.Domain`, referencing `Subscription` directly inside `Project`, or writing a SQL `JOIN` / `FOREIGN KEY` between `auditandcompliance.ComplianceReports` and `projectmanagement.Projects`. | `NetArchTest.Rules` + MSBuild graph scan + Roslyn/ScriptDom SQL migration scanner + SQL Server `sys.foreign_keys` & schema-scoped DB principal permission tests |

### 2.2 Dynamic and Contract Fitness Functions (`FF-06` .. `FF-07`)

| ID | Guard name | Scope | Measurable predicate / SLO & workload | Verification tool & CI enforcement |
|---|---|---|---|---|
| **FF-06** | **Contract compliance (Contract-First)** | `ProjectManagement` HTTP client adapter ↔ `AccessAudit.AuditAndCompliance.Presentation` API against `docs/contracts/openapi-audit-and-compliance.yaml` | **100%** of HTTP responses observed in CI match the declared operation, status code (`200`, `201`, `400`, `404`, `409`, `422`, `503`), media type (`application/json` or `application/problem+json`), and OpenAPI 3.1 / JSON Schema 2020-12 definitions (including required `ProblemDetails.errorCode`, `additionalProperties: false` rejection of unknown request fields, Lab 2 `WebsiteUrl`/`WcagVersion`/`AuditScore` constraints, and OpenAPI 3.1 nullable fields). All 3 operations (`evaluateAuditScope`, `getComplianceReport`, `reevaluateComplianceReport`) and all documented error paths are executed via deterministic fixtures and fault injection; **0** schema mismatches, **0** undocumented status codes, **0** skipped test cases. | `WebApplicationFactory` + OpenAPI 3.1 / JSON Schema 2020-12 validator (`JsonSchema.Net` / `Spectral` / `oasdiff`) in CI; fails PR and blocks container image publish on any violation. |
| **FF-07** | **Performance, reliability, and idempotency** | `POST /api/v1/compliance-evaluations`, `GET /api/v1/compliance-reports/{complianceReportId}`, `POST /api/v1/compliance-reports/{complianceReportId}/re-evaluations` (`ProjectManagement` → `AuditAndCompliance`) | **Latency budget:** `p95 < 400 ms` per operation (`p99 < 800 ms`) under steady CI load of **20 requests/s for 5 minutes** (after 30 s warm-up) against a deterministic AI/scoring stub (50 ms simulated latency). **Reliability budget:** `HTTP 5xx < 0.5%` of total requests over any rolling 5-minute window (excluding dedicated fault-injection runs testing `503`). **Idempotency guarantee:** **0 duplicate compliance evaluations or re-evaluations**—replaying 100 distinct UUID `Idempotency-Key` values 5 times each (including concurrent retries) must create exactly 1 persisted `ComplianceReport` / evaluation record per unique key and replay the identical terminal HTTP status/body; reusing an existing `Idempotency-Key` with a different request payload must return `409 Conflict` (`compliance.idempotency_conflict`) with zero side effects. | `k6` load & soak suite + xUnit concurrent idempotency integration tests + database row-count assertions + OpenTelemetry / Prometheus alerts; CI fails immediately on any SLO breach or duplicate operation. |

### 2.3 Guard Placement Diagram (`flowchart TB`)

```mermaid
flowchart TB
    subgraph PM["ProjectManagement Service (src/Services/ProjectManagement)"]
        PMP["Presentation\nProjectsController"]
        PMA["Application - FF-03\nHandlers / IProjectManagementService"]
        PMD["Domain - FF-01, FF-02\nProject, AuditScope, WebsiteUrl, WcagVersion"]
        PMI["Infrastructure\nSqlProjectRepository + HttpComplianceClient"]
        DB_PM[("SQL Schema:\nprojectmanagement")]
        PMP --> PMA --> PMD
        PMI --> PMA
        PMA -. port dispatch .-> PMI
        PMI --- DB_PM
    end

    subgraph AC["AuditAndCompliance Service (src/Services/AuditAndCompliance)"]
        ACP["Presentation API - FF-06\n/api/v1/compliance-* (OpenAPI 3.1)"]
        ACA["Application - FF-03\n*CommandHandler / *QueryHandler (internal sealed)"]
        ACD["Domain - FF-01, FF-02\nComplianceReport, AuditScore, IWcagScoringPolicy"]
        ACI["Infrastructure\nSqlComplianceRepository + AiRemediationAdapter"]
        DB_AC[("SQL Schema:\nauditandcompliance")]
        ACP --> ACA --> ACD
        ACI --> ACA
        ACA -. port dispatch .-> ACI
        ACI --- DB_AC
    end

    PMI -->|"HTTP OpenAPI 3.1\nFF-05, FF-06, FF-07 (Idempotency-Key)"| ACP
    DB_PM -. "FORBIDDEN cross-schema FK / JOIN (FF-05)" .-> DB_AC
    PMD -. "FORBIDDEN using / project reference (FF-05)" .-> ACD

    subgraph AB["AccountAndBilling Service (Lab 3 ACL Boundary)"]
        ABA["Application - FF-03\nIPaymentGatewayPort"]
        ABD["Domain - FF-01, FF-02\nSubscription, MoneyAmount, CardDeclinedException"]
        ACL["Infrastructure.Acl - FF-04 (internal)\nPaymentGatewayAcl / Translator / HttpAdapter / Gateway*Dto"]
        PG["External Payment Gateway"]
        ABA --> ABD
        ACL --> ABA
        ACL --> PG
    end

    AB -->|"SubscriptionActivated event (FF-05)"| PM
```

### 2.4 Machine-Readable Generation Contract for `CleanArchitectureGuardTests` (ANC Lab 5–6)

An AI coding agent generating `tests/Architecture/AccessAudit.Architecture.Tests/CleanArchitectureGuardTests.cs` (or per-service architecture test suites) MUST implement the following 5 deterministic test methods from this specification:

1. **`FF01_DomainHasNoTechnologyDependencies`**
   - Load assemblies: `AccessAudit.ProjectManagement.Domain`, `AccessAudit.AuditAndCompliance.Domain`, `AccessAudit.AccountAndBilling.Domain`.
   - Assert every expected assembly is loaded (fail fast if missing—no vacuous pass).
   - Assert `Types.InAssembly(domainAssembly).ShouldNot().HaveDependencyOnAny(...)` covering `AccessAudit.*.Application`, `AccessAudit.*.Infrastructure`, `AccessAudit.*.Presentation`, `Microsoft.EntityFrameworkCore`, `Dapper`, `NHibernate`, `Microsoft.AspNetCore`, `System.Net.Http`, `RestSharp`, `MassTransit`, `RabbitMQ.Client`, `Confluent.Kafka`, `Stripe`, `OpenAI`.
   - Parse each `*.Domain.csproj` XML to verify zero forbidden `<PackageReference>` or `<ProjectReference>` entries.
2. **`FF02_DomainStateIsEncapsulated`**
   - Inspect all non-abstract classes and records in `*.Domain.Aggregates`, `*.Domain.Entities`, and `*.Domain.ValueObjects`.
   - Assert zero properties have a public setter (`prop.SetMethod is { IsPublic: true }`) and zero mutable public instance fields exist (`!field.IsInitOnly && !field.IsLiteral`).
   - Assert every collection property returns `IReadOnlyCollection<T>`, `IReadOnlyList<T>`, or `IReadOnlySet<T>` (never `List<T>` or `ICollection<T>`).
   - Report `[FF-02]`, declaring type full name, and offending member name on failure.
3. **`FF03_ApplicationAndHandlersAreIsolated`**
   - Load all `AccessAudit.<Service>.Application` assemblies.
   - Assert zero dependencies on any `*.Infrastructure` or `*.Presentation` namespace/assembly.
   - Find all concrete classes whose name ends with `CommandHandler` or `QueryHandler`; assert `!type.IsPublic && !type.IsNestedPublic && type.IsSealed && !type.IsNested`.
4. **`FF04_PaymentGatewayTypesStayInsideAcl`**
   - Load `AccessAudit.AccountAndBilling.Domain`, `.Application`, and `.Infrastructure`.
   - Assert every type in `AccessAudit.AccountAndBilling.Infrastructure.Acl` (including `PaymentGatewayAcl`, `PaymentGatewayTranslator`, `HttpPaymentGatewayAdapter`, and all `Gateway*Dto` types) has `!type.IsPublic && !type.IsNestedPublic`.
   - Assert `AccessAudit.AccountAndBilling.Domain` and `.Application` have zero dependencies on `AccessAudit.AccountAndBilling.Infrastructure.Acl` or any `Gateway*Dto` type, and verify `IPaymentGatewayPort` method parameter/return types reside strictly in `System.*` or `AccessAudit.AccountAndBilling.Domain.*`.
5. **`FF05_ServicesAndSchemasAreIsolated`**
   - For each service `S` in `{ProjectManagement, AuditAndCompliance, AccountAndBilling}`, collect all assemblies `AccessAudit.<S>.*` and assert zero `<ProjectReference>` and zero compiled type dependencies to any assembly/namespace belonging to any other service `O != S`.
   - Scan EF Core migrations and `*.Infrastructure` configurations to assert each `DbContext` sets its owned default schema (`projectmanagement`, `auditandcompliance`, `accountandbilling`) and contains zero foreign keys or table mappings targeting another service's schema.
- **Negative fixture verification:** Every guard test must be verified against at least one intentional violation fixture (e.g., temporary public setter, cross-service reference, or public `Gateway*Dto`) during authoring to confirm the guard fails with rule ID + offending type name.

---

## Stage 3 — Contract-First Specification and Versioning Policy

### 3.1 Contract Summary

- **Provider (Upstream `[U]`):** `AuditAndCompliance` (`http://localhost:5242` locally, `http://accessaudit-audit-and-compliance:8080` in Docker Compose).
- **Consumer (Downstream `[D]`):** `ProjectManagement` (invokes WCAG compliance evaluations after `ExtractDom()` and reads `ComplianceReport` results for `InteractiveIssueDashboardDto`).
- **Contract File:** `docs/contracts/openapi-audit-and-compliance.yaml` (OpenAPI `3.1.0`, version `1.0.0`).
- **Operations (3 endpoints under `/api/v1/`):**
  1. `POST /api/v1/compliance-evaluations` (`operationId: evaluateAuditScope`) — submits captured `AuditScope` (`projectId`, `auditScopeId`, `websiteUrl`, `wcagVersion`, `domSnapshot`, `screenshotReferences`) with mandatory UUID `Idempotency-Key`.
  2. `GET /api/v1/compliance-reports/{complianceReportId}` (`operationId: getComplianceReport`) — reads current evaluation status, `auditScore` (`0–100`), `wcagVersion`, and nullable `aiRemediationSummary` / `failureReason`.
  3. `POST /api/v1/compliance-reports/{complianceReportId}/re-evaluations` (`operationId: reevaluateComplianceReport`) — re-evaluates an existing report against a target `wcagVersion` (`"2.0"|"2.1"|"2.2"`) with mandatory UUID `Idempotency-Key`.

### 3.2 Versioning and Backward Compatibility Policy

1. **URI Major Versioning + Semantic Contract Versioning:**
   - The major API version is embedded in the URI prefix (`/api/v1/`). The OpenAPI `info.version` follows SemVer starting at `1.0.0`.
   - **Patch (`1.0.x`)**: Documentation/example clarifications or bug fixes with zero wire-format changes.
   - **Minor (`1.x.0`)**: Backward-compatible additions only (new optional response fields, new optional request fields with safe server-side defaults, new endpoints).
   - **Major (`/api/v2/`, `2.0.0`)**: Any breaking change—removing/renaming fields or endpoints, changing field types or JSON Schema constraints (`minimum`, `maximum`, `pattern`, `enum` removals), adding a new required request property, or altering HTTP status semantics.
2. **Non-Breaking Evolution Rules in `v1`:**
   - **Provider-first deployment:** Because `*Request` schemas enforce `additionalProperties: false`, new optional request fields must be deployed to `AuditAndCompliance` **before** `ProjectManagement` starts sending them.
   - **Tolerant Reader in consumers:** `ProjectManagement` maps responses into its own local DTOs (never referencing `AuditAndCompliance` assemblies), ignores unknown JSON properties in responses, and maps unrecognized future `status` values to an explicit `UnknownOrPending` state that triggers safe reconciliation instead of marking a project `AuditCompleted`.
   - **Error contract stability:** Every `400`, `404`, `409`, `422`, and `503` response uses `application/problem+json` with a stable `errorCode` (`^(audit|compliance|project)\.[a-z_]+$`) matching AccessAudit's `DomainException.Code` convention. *(Aligned in Lab 5: `ProjectManagement`'s `DomainExceptionHandler.cs` now returns `errorCode`.)*
3. **Breaking Change Lifecycle (Expand → Migrate / Sunset → Contract):**
   - **Expand:** Introduce `/api/v2/...` alongside `/api/v1/...` in a separate OpenAPI contract (`openapi-audit-and-compliance-v2.yaml`) while keeping `/api/v1/` fully operational.
   - **Migrate / Sunset:** Publish `Deprecation: true` and `Sunset: <RFC 8594 date>` headers on `/api/v1/` responses, migrate `ProjectManagement` to `/api/v2/`, and monitor traffic metrics.
   - **Contract:** Remove `/api/v1/` only after the announced `Sunset` date has passed, at least **14 consecutive days of zero v1 production traffic** are recorded, and both team members approve the removal PR.
4. **Automated CI Governance:**
   - Every PR modifying `docs/contracts/openapi-audit-and-compliance.yaml` runs OpenAPI 3.1 linting (`Spectral`) and breaking-change detection (`oasdiff breaking`) against the main branch baseline. Breaking changes inside `/api/v1/` automatically fail CI.
   - Contract changes and database migrations require review from both project team members.

---

## Definition of Done — Lab 4 Task 1

- [x] `FF-01` .. `FF-05` specified with concrete AccessAudit namespaces, aggregates, Value Objects, ACL classes, services, and SQL schemas.
- [x] `FF-06` .. `FF-07` specified with measurable numeric SLOs (`100%` schema compliance, `p95 < 400 ms`, `HTTP 5xx < 0.5%`, `0` duplicate operations).
- [x] Mermaid `flowchart TB` diagram drawn showing guard placement across `ProjectManagement`, `AuditAndCompliance`, and the `AccountAndBilling` ACL boundary.
- [x] Specification formatted with explicit `CleanArchitectureGuardTests` test contracts and paired with root `AGENTS.md`.
- [x] OpenAPI 3.1.0 contract created at `docs/contracts/openapi-audit-and-compliance.yaml` with 3 `/api/v1/` operations, `Idempotency-Key` on all `POST` endpoints, Lab 2 VO constraints, OpenAPI 3.1 nullables, and shared `ProblemDetails` with `errorCode`.
- [x] Versioning and backward compatibility policy defined (Expand → Migrate/Sunset → Contract).
