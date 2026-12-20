# AccessAudit Architecture Rules for Contributors and AI Agents

Before modifying code, migrations, or contracts, read:
- `docs/architecture/aggregates-and-invariants.md` (Lab 2 Value Objects & strongly typed IDs)
- `docs/architecture/stateDiagram-ProjectAudit.md` (Lab 2 Project Audit lifecycle & core invariants)
- `docs/architecture/context-map.md` (Lab 3 Bounded Contexts, Context Map & Payment Gateway ACL)
- `docs/architecture/fitness-functions.md` (Lab 4 Architectural Fitness Functions `FF-01`..`FF-07` & versioning policy)
- `docs/architecture/rest-and-error-catalog.md` (HTTP status codes, `errorCode`, idempotency protocol)
- `docs/architecture/resilience-policies.md` (timeouts, retries, circuit breakers)
- `docs/architecture/kafka-topology.md` (Lab 7 Kafka topics, partition keys, consumer groups, event contracts, `.dlq` rules)
- `docs/contracts/openapi-audit-and-compliance.yaml` (Lab 4 Contract-First OpenAPI 3.1.0 specification)

If any required artifact or prerequisite is missing, report it explicitly instead of inventing behavior.

## Architectural Fitness Functions (Non-Negotiable Guards)

- **FF-01 (Domain purity):** `AccessAudit.ProjectManagement.Domain`, `AccessAudit.AuditAndCompliance.Domain`, and `AccessAudit.AccountAndBilling.Domain` must never reference `*.Application`, `*.Infrastructure`, `*.Presentation`, EF Core/ORMs, ASP.NET Core, `System.Net.Http`, message brokers, or external payment/AI SDKs.
- **FF-02 (Aggregate & VO encapsulation):** Keep all invariants inside domain constructors and methods (`Project`, `AuditScope`, `ComplianceReport`, `Subscription`, `WebsiteUrl`, `WcagVersion`, `AuditScore`, `MoneyAmount`). No `public set` or mutable public fields on domain types; expose collections strictly as `IReadOnlyCollection<T>`. Preserve all Lab 2 exceptions (`InvalidWebsiteUrlException`, `UnsupportedWcagVersionException`, `EmptyDomException`, `InvalidProjectIdException`, `InvalidProjectAuditTransitionException`, `ProjectNotFoundException`, `InvalidAuditScoreException`, `InvalidCurrencyException`, `CurrencyMismatchException`, `CardDeclinedException`).
- **FF-03 (Application isolation & CQRS):** `AccessAudit.*.Application` depends only on its own `*.Domain` and ports—never on `*.Infrastructure` or `*.Presentation`. All concrete `*CommandHandler` and `*QueryHandler` classes must be `internal sealed`.
- **FF-04 (Payment Gateway ACL containment):** Keep `PaymentGatewayAcl`, `PaymentGatewayTranslator`, `HttpPaymentGatewayAdapter`, and all foreign `Gateway*Dto` types `internal` inside `AccessAudit.AccountAndBilling.Infrastructure.Acl`. `IPaymentGatewayPort` in `AccessAudit.AccountAndBilling.Application.Ports` must expose only domain types (`SubscriptionId`, `MoneyAmount`, `PaymentToken`, `PaymentAuthorizationResult`, `PaymentRefundResult`)—never raw card numbers or foreign DTOs.
- **FF-05 (Microservice & schema autonomy):** Never add `<ProjectReference>`, `using`, or shared domain binaries across `src/Services/ProjectManagement`, `src/Services/AuditAndCompliance`, and `src/Services/AccountAndBilling`. Keep database schemas strictly separated (`projectmanagement`, `auditandcompliance`, `accountandbilling`) with zero shared tables, cross-schema `FOREIGN KEY`s, or cross-schema `JOIN`s. Communicate only via versioned HTTP contracts or integration events using service-local DTOs.
- **FF-06 (Contract-First OpenAPI compliance):** Update `docs/contracts/openapi-audit-and-compliance.yaml` before changing controllers or HTTP clients. Every `POST` endpoint requires a UUID `Idempotency-Key` header. Request schemas enforce `additionalProperties: false`. All error responses (`400`, `404`, `409`, `422`, `503`) return `application/problem+json` with `errorCode`. Never introduce breaking changes inside `/api/v1/`; consumers must be tolerant readers and handle unknown statuses safely.
- **FF-07 (Performance, reliability & idempotency):** Keep `p95 < 400 ms` and `HTTP 5xx < 0.5%` under defined load, with zero duplicate evaluations or charges for repeated `Idempotency-Key` requests. Replaying the same key with a different payload must return `422` (`idempotency.payload_mismatch`); a parallel request with the same key returns `409` with `Retry-After`. Reconcile uncertain external/gateway outcomes before retrying.
## Documentation Map (Single Source of Truth)

| Question | Read |
|---|---|
| Aggregates, Value Objects, invariants, exception codes | `docs/architecture/aggregates-and-invariants.md` |
| Project audit lifecycle, scoring strategy | `docs/architecture/stateDiagram-ProjectAudit.md` |
| Context relations, payment gateway ACL mapping table | `docs/architecture/context-map.md` |
| Layer and service guards | `docs/architecture/fitness-functions.md` |
| HTTP status codes, `errorCode`, idempotency protocol | `docs/architecture/rest-and-error-catalog.md` |
| Timeouts, retries, circuit breakers | `docs/architecture/resilience-policies.md` |
| Kafka topics, partition keys, consumer groups, event contracts, `.dlq` | `docs/architecture/kafka-topology.md` |
| Wire format of AuditAndCompliance | `docs/contracts/openapi-*.yaml` |

Code must follow these files. When code and a document disagree, stop and report it; do not silently pick one.

Folder names are historical: `AccessAudit.AuditEngine.*` holds the AccountAndBilling projects and `AccessAudit.ComplianceAndAI.*` holds the AuditAndCompliance projects. Project, assembly and namespace names are correct.

## Commands

```powershell
dotnet build AccessAudit.sln
dotnet test AccessAudit.sln                                   # IntegrationTests need a running Docker engine
dotnet test tests/Architecture/AccessAudit.Architecture.Tests # fast guard, run after every change
docker compose up -d --build --wait                           # needs .env, copied from .env.example
```

Migrations (after `dotnet tool restore`): `dotnet ef migrations add <Name> -p <Infrastructure project> -s <Presentation project> -o Persistence/Migrations`.

## Work Protocol: Plan → Red → Green

1. **Plan:** name the document section, the files and the tests you are going to touch. No code yet.
2. **Red:** write the tests first and run them. They must fail because the behavior is missing, not because of a compile error in the test. Show the output.
3. **Green:** write the smallest code that passes. Never edit a test only to make it pass.
4. Run the architecture tests and the whole suite, then report exact results.

## Layer Rules

- **Domain:** plain C#. No packages or project references, no public setters, no ORM attributes. State changes only through constructors and domain methods, which throw sealed exceptions derived from the service's own base domain exception.
- **Application:** commands, queries, handlers and ports. No EF Core, no ASP.NET Core.
- **Infrastructure:** EF Core, HTTP and Redis adapters. `DbContext`, repositories, stores and `Acl` types are `internal sealed`; only `DependencyInjection` is public.
- **Presentation:** controllers map a request to one command or query and return the result. No business rules and no error mapping; exceptions are mapped centrally by an `IExceptionHandler`.

## CQRS

- A **command** loads a tracked aggregate, calls its domain method and saves.
- A **query** uses `.AsNoTracking()`, returns a DTO and never changes state.
- One handler per use case, `internal sealed`, registered in `AddApplication()`.

## Anti-Corruption Layer (`Infrastructure/Acl`)

- `IPaymentGatewayPort` (Application/Ports) → `PaymentGatewayAcl` (facade) → `PaymentGatewayTranslator` (pure mapping, no I/O) + `HttpPaymentGatewayAdapter` (network only, no mapping).
- Format and parse with `CultureInfo.InvariantCulture`. Money is integer cents on the wire; never round silently.
- Foreign error codes become our exceptions. An unknown code means "outcome unknown" (`PaymentGatewayUnavailableException`), never "declined" and never "paid".

## Tests

- Arrange, Act, Assert; name `Method_WhenCondition_ShouldExpectedResult` (the word `Should` may be omitted).
- Assert observable results. No tautological mocks, i.e. tests that only check what the mock was told to return.
- Integration tests run on real SQL Server and Redis (Testcontainers) with real migrations. **Forbidden there:** `UseInMemoryDatabase`, SQLite, mocked repositories, mocked caches.

## HTTP Contract (Lab 6)

- Contract first: change `docs/contracts/openapi-*.yaml` before the code. DTO names, types, nullability and status codes match the schemas 1:1. Enums are strings.
- Every `POST` takes a UUID `Idempotency-Key`. The server stores it with a SHA-256 hash of the request in the same SQL transaction as the result.

| Situation | Response |
|---|---|
| New key | normal result |
| Same key, same request | stored response and `Idempotent-Replayed: true` |
| Same key, request still running | `409 idempotency.request_in_progress` and `Retry-After` |
| Same key, different request | `422 idempotency.payload_mismatch` |

- Secrets live only in `.env` (ignored by git), user-secrets or environment variables.

## Kafka & Event-Driven Messaging (Lab 7)

Follow `docs/architecture/kafka-topology.md` as the single source of truth for topics, `group.id` names (`<system>-<consuming-context>-cg`), and event schemas:

- **Partition Key & Producer durability:** Always set `Message.Key` to the owning aggregate ID (`ProjectId` for `projectmanagement.audit-events.v1` and `auditandcompliance.compliance-events.v1`; `SubscriptionId` for `accountandbilling.subscription-snapshots.v1`)—never `null` and never random `EventId`. Set `correlation-id` and `event-type` headers, `Acks = Acks.All`, and `EnableIdempotence = true`.
- **Manual Commit after DB save (`At-Least-Once`):** Always set `EnableAutoCommit = false`, `EnableAutoOffsetStore = false`, and `PartitionAssignmentStrategy = PartitionAssignmentStrategy.CooperativeSticky`. Call `_consumer.Commit(result)` **only after** `SaveChangesAsync()` succeeds in the consumer's local SQL schema.
- **Fresh DI scope per message:** Inside every consumer `BackgroundService`, inject `IServiceScopeFactory` and open a fresh `await using var scope = _scopeFactory.CreateAsyncScope();` for each message—never inject `DbContext` or scoped handlers directly into a singleton host.
- **Poison Pill → `.dlq` vs Business Rejection → Event:** Dispatch messages by the `event-type` header (skip + commit valid unsubscribed lifecycle events on a shared aggregate topic). Route non-retriable deserialization/schema errors (`JsonException`, empty required IDs) with **0 retries** to `<topic>.dlq` (`Acks = Acks.All`) with unchanged raw `Value` and `x-original-*` / `x-exception-*` headers, calling `_consumer.Commit(result)` **only after** `.dlq` acknowledges the write. Never send business rejections (`UnsupportedWcagVersionException`, `EmptyDomException`) to `.dlq`; publish `ComplianceEvaluationFailedEvent` instead.
- **Containment & Outbox:** Keep `Confluent.Kafka` and all producer/consumer classes `internal sealed` in `AccessAudit.<Service>.Infrastructure.Messaging` (`FF-01`, `FF-03`, `FF-04`). Duplicate event `record` definitions locally in each service's `Application.IntegrationEvents` (`FF-05`—no shared event assemblies). Once the Transactional Outbox (`OutboxMessages`) is introduced (Lab 8/11), CQRS handlers must never call `ProduceAsync` directly (direct calls are only for Lab 10 before replacing them with Outbox in Lab 11).

## Verification & Build Discipline

- `Directory.Build.props` enables `TreatWarningsAsErrors=true` and `RestorePackagesWithLockFile=true`. Do not introduce compiler warnings or modify package lock files unnecessarily.
- Run `dotnet build AccessAudit.sln` and `dotnet test AccessAudit.sln` after changes, plus any architecture (`CleanArchitectureGuardTests`), contract, and load checks defined in `docs/architecture/fitness-functions.md`.
- Never weaken or bypass fitness functions to make tests pass. Report exact command results and any unexecuted checks honestly.
