# AccessAudit Architecture Rules for Contributors and AI Agents

Before modifying code, migrations, or contracts, read:
- `docs/architecture/aggregates-and-invariants.md` (Lab 2 Value Objects & strongly typed IDs)
- `docs/architecture/stateDiagram-ProjectAudit.md` (Lab 2 Project Audit lifecycle & core invariants)
- `docs/architecture/context-map.md` (Lab 3 Bounded Contexts, Context Map & Payment Gateway ACL)
- `docs/architecture/fitness-functions.md` (Lab 4 Architectural Fitness Functions `FF-01`..`FF-07` & versioning policy)
- `docs/contracts/openapi-audit-and-compliance.yaml` (Lab 4 Contract-First OpenAPI 3.1.0 specification)

If any required artifact or prerequisite is missing, report it explicitly instead of inventing behavior.

## Architectural Fitness Functions (Non-Negotiable Guards)

- **FF-01 (Domain purity):** `AccessAudit.ProjectManagement.Domain`, `AccessAudit.AuditAndCompliance.Domain`, and `AccessAudit.AccountAndBilling.Domain` must never reference `*.Application`, `*.Infrastructure`, `*.Presentation`, EF Core/ORMs, ASP.NET Core, `System.Net.Http`, message brokers, or external payment/AI SDKs.
- **FF-02 (Aggregate & VO encapsulation):** Keep all invariants inside domain constructors and methods (`Project`, `AuditScope`, `ComplianceReport`, `Subscription`, `WebsiteUrl`, `WcagVersion`, `AuditScore`, `MoneyAmount`). No `public set` or mutable public fields on domain types; expose collections strictly as `IReadOnlyCollection<T>`. Preserve all Lab 2 exceptions (`InvalidWebsiteUrlException`, `UnsupportedWcagVersionException`, `EmptyDomException`, `InvalidProjectIdException`, `InvalidProjectAuditTransitionException`, `ProjectNotFoundException`, `InvalidAuditScoreException`, `InvalidCurrencyException`, `CurrencyMismatchException`, `CardDeclinedException`).
- **FF-03 (Application isolation & CQRS):** `AccessAudit.*.Application` depends only on its own `*.Domain` and ports—never on `*.Infrastructure` or `*.Presentation`. All concrete `*CommandHandler` and `*QueryHandler` classes must be `internal sealed`.
- **FF-04 (Payment Gateway ACL containment):** Keep `PaymentGatewayAcl`, `PaymentGatewayTranslator`, `HttpPaymentGatewayAdapter`, and all foreign `Gateway*Dto` types `internal` inside `AccessAudit.AccountAndBilling.Infrastructure.Acl`. `IPaymentGatewayPort` in `AccessAudit.AccountAndBilling.Application.Ports` must expose only domain types (`SubscriptionId`, `MoneyAmount`, `PaymentToken`, `PaymentAuthorizationResult`, `PaymentRefundResult`)—never raw card numbers or foreign DTOs.
- **FF-05 (Microservice & schema autonomy):** Never add `<ProjectReference>`, `using`, or shared domain binaries across `src/Services/ProjectManagement`, `src/Services/AuditAndCompliance`, and `src/Services/AccountAndBilling`. Keep database schemas strictly separated (`projectmanagement`, `auditandcompliance`, `accountandbilling`) with zero shared tables, cross-schema `FOREIGN KEY`s, or cross-schema `JOIN`s. Communicate only via versioned HTTP contracts or integration events using service-local DTOs.
- **FF-06 (Contract-First OpenAPI compliance):** Update `docs/contracts/openapi-audit-and-compliance.yaml` before changing controllers or HTTP clients. Every `POST` endpoint requires a UUID `Idempotency-Key` header. Request schemas enforce `additionalProperties: false`. All error responses (`400`, `404`, `409`, `422`, `503`) return `application/problem+json` with `errorCode`. Never introduce breaking changes inside `/api/v1/`; consumers must be tolerant readers and handle unknown statuses safely.
- **FF-07 (Performance, reliability & idempotency):** Keep `p95 < 400 ms` and `HTTP 5xx < 0.5%` under defined load, with zero duplicate evaluations or charges for repeated `Idempotency-Key` requests. Replaying the same key with a different payload must return `409 Conflict`. Reconcile uncertain external/gateway outcomes before retrying.

## Verification & Build Discipline

- `Directory.Build.props` enables `TreatWarningsAsErrors=true` and `RestorePackagesWithLockFile=true`. Do not introduce compiler warnings or modify package lock files unnecessarily.
- Run `dotnet build AccessAudit.sln` and `dotnet test AccessAudit.sln` after changes, plus any architecture (`CleanArchitectureGuardTests`), contract, and load checks defined in `docs/architecture/fitness-functions.md`.
- Never weaken or bypass fitness functions to make tests pass. Report exact command results and any unexecuted checks honestly.
