# AccessAudit — Lab 5: REST Resource Catalog, Idempotency-Key Architecture & RFC 9457 Error Catalog

## Scope and Traceability

This specification completes **Lab 5 (Task 1 & Task 2)** for the **WCAG AccessAudit System**, building directly on the repository's existing architectural artifacts and source code:

- Lab 2 Value Objects & Strongly Typed IDs: `docs/architecture/aggregates-and-invariants.md`
- Lab 2 Aggregate Lifecycle & Core Invariants: `docs/architecture/stateDiagram-ProjectAudit.md`
- Lab 3 Bounded Contexts, Context Map & Payment Gateway ACL: `docs/architecture/context-map.md`
- Lab 4 Architectural Fitness Functions (`FF-01`..`FF-07`): `docs/architecture/fitness-functions.md`
- Lab 4/5 Contract-First OpenAPI 3.1 Specification: `docs/contracts/openapi-audit-and-compliance.yaml`
- Lab 6 Resilience Policies (consumer of `IsRetriable` matrix): `docs/architecture/resilience-policies.md`

---

## Task 1 — Stage 1: REST Resource Catalog (State Machine & CQRS Mapping)

### 1.1 Mapping the Lab 2 State Machine (`ProjectAuditState`) and Cross-Service Operations

The Lab 2 aggregate lifecycle for `Project` (`Registered → DomExtracted → AuditCompleted | AuditFailed`) and cooperating operations across `AuditAndCompliance` and `AccountAndBilling` are modeled at **Richardson Maturity Model (RMM) Level 2/3** using **noun-based intention sub-resources**.

> **Design rule — No anemic `PUT` over the whole aggregate:** AccessAudit prohibits `PUT /api/v1/projects/{projectId}` with a raw `state` field that would allow callers to bypass `Project.ExtractDom()`, `Project.CompleteAudit()`, or `Project.FailAudit()` (`FF-02`). Every state transition is exposed as a dedicated intention sub-resource (`POST .../dom-captures`, `POST .../audit-completion`, `POST .../audit-failure`), while `PUT .../audit-parameters` updates only the naturally idempotent WCAG perimeter sub-resource (`WcagVersion`).

> **Code alignment note:** The existing Lab 4 `ProjectsController.cs` currently exposes prototype routes under `/api/projects/{projectId}/complete`, `/fail`, and `/captures`. In accordance with the repository's Contract-First rule (`FF-06`), the table below defines the target versioned `/api/v1/` REST catalog with pure noun-based intention sub-resources for implementation in the API hardening phase without altering existing C# controllers prematurely.

| Microservice | HTTP method and URI path (`/api/v1/...`) | CQRS command / query | Required initial state $\rightarrow$ target state of the aggregate | Success code (`200` / `201` / `202` / `204`) | Safe? | Idempotent (by definition / through `Idempotency-Key`)? |
|---|---|---|---|---|---|---|
| `ProjectManagement` | `POST /api/v1/projects` | `RegisterWebsiteCommand` | `(none)` $\rightarrow$ `Registered` | `201 Created` (`Location: /api/v1/projects/{projectId}`) | No | Yes, through `Idempotency-Key` |
| `ProjectManagement` | `GET /api/v1/projects` | `GetProjectsQuery` | Any existing projects $\rightarrow$ unchanged (cursor-paginated collection) | `200 OK` | Yes | Yes, by definition |
| `ProjectManagement` | `GET /api/v1/projects/{projectId}` | `GetProjectQuery` | `Registered \| DomExtracted \| AuditCompleted \| AuditFailed` $\rightarrow$ unchanged | `200 OK` | Yes | Yes, by definition |
| `ProjectManagement` | `PUT /api/v1/projects/{projectId}/audit-parameters` | `SelectAuditParametersCommand` | `Registered \| DomExtracted` $\rightarrow$ unchanged (`WcagVersion` set to `2.0`/`2.1`/`2.2`) | `200 OK` | No | Yes, by definition (sub-resource replacement) |
| `ProjectManagement` | `POST /api/v1/projects/{projectId}/dom-captures` | `ExtractDomAndCaptureScreenshotsCommand` | `Registered \| DomExtracted` $\rightarrow$ `DomExtracted` (forbidden from terminal states) | `201 Created` (`Location: /api/v1/projects/{projectId}/scopes/{scopeId}`) | No | Yes, through `Idempotency-Key` |
| `ProjectManagement` | `POST /api/v1/projects/{projectId}/audit-completion` | `CompleteAuditCommand` | `DomExtracted` $\rightarrow$ `AuditCompleted` | `200 OK` | No | Yes, through `Idempotency-Key` |
| `ProjectManagement` | `POST /api/v1/projects/{projectId}/audit-failure` | `FailAuditCommand` | `DomExtracted` $\rightarrow$ `AuditFailed` | `200 OK` | No | Yes, through `Idempotency-Key` |
| `ProjectManagement` | `DELETE /api/v1/projects/{projectId}` | `DeleteProjectCommand` | Any existing state $\rightarrow$ `(deleted)` | `204 No Content` | No | Yes, by definition |
| `ProjectManagement` | `GET /api/v1/projects/{projectId}/dashboard` | `GetProjectDashboardQuery` | Any existing state $\rightarrow$ unchanged (`InteractiveIssueDashboardDto`) | `200 OK` | Yes | Yes, by definition |
| `AuditAndCompliance` | `POST /api/v1/compliance-evaluations` | `EvaluateAuditScopeCommand` | `(none)` $\rightarrow$ `ComplianceReport` (`Pending` $\rightarrow$ `Completed \| Failed`) | `201 Created` (`Location: /api/v1/compliance-reports/{complianceReportId}`) | No | Yes, through `Idempotency-Key` |
| `AuditAndCompliance` | `GET /api/v1/compliance-reports` | `ListComplianceReportsQuery` | Any existing reports $\rightarrow$ unchanged (cursor-paginated collection) | `200 OK` | Yes | Yes, by definition |
| `AuditAndCompliance` | `GET /api/v1/compliance-reports/{complianceReportId}` | `GetComplianceReportQuery` | `Pending \| Completed \| Failed` $\rightarrow$ unchanged | `200 OK` | Yes | Yes, by definition |
| `AuditAndCompliance` | `POST /api/v1/compliance-reports/{complianceReportId}/re-evaluations` | `ReevaluateComplianceReportCommand` | `Completed \| Failed` $\rightarrow$ `Pending` $\rightarrow$ `Completed \| Failed` | `202 Accepted` (`Location: /api/v1/compliance-reports/{complianceReportId}`)* | No | Yes, through `Idempotency-Key` |
| `AccountAndBilling` | `POST /api/v1/subscriptions/{subscriptionId}/payment-authorizations` | `ProcessSubscriptionPaymentCommand` | `Inactive (IsActive = false)` $\rightarrow$ `Active (IsActive = true)` | `201 Created` (`Location: /api/v1/subscriptions/{subscriptionId}`) | No | Yes, through `Idempotency-Key` |

*\*Note on `re-evaluations` status code:* Synchronous scoring against small DOM snapshots completes immediately and returns `200 OK` (`ComplianceReportDto`, preserving full compatibility with `openapi-audit-and-compliance.yaml` `v1.0.0`), while asynchronous AI-enriched re-evaluations return `202 Accepted` with a `Location` header pointing to `GET /api/v1/compliance-reports/{complianceReportId}` for status polling.

#### Conscious Choice of `2xx` Success Codes (All 4 Distinct Codes Used)

1. **`200 OK`** — Used for read queries (`GET`) and synchronous state transitions or sub-resource replacements that return the updated representation (`PUT .../audit-parameters`, `POST .../audit-completion`, `POST .../audit-failure`, synchronous `re-evaluations`).
2. **`201 Created`** — Used whenever a new aggregate or child resource is created (`POST /api/v1/projects`, `POST .../dom-captures`, `POST /api/v1/compliance-evaluations`, `POST .../payment-authorizations`); every `201 Created` response includes a **`Location`** header pointing to the canonical `GET` URI of the newly created resource.
3. **`202 Accepted`** — Used for asynchronous compliance re-evaluation jobs (`POST /api/v1/compliance-reports/{complianceReportId}/re-evaluations` when queued for LLM remediation) so the caller receives a `Location` header to poll `GET /api/v1/compliance-reports/{complianceReportId}` without blocking HTTP worker threads.
4. **`204 No Content`** — Used for `DELETE /api/v1/projects/{projectId}` where no response body is needed after successful removal.

---

### 1.2 Collection Query Design, Pagination Strategy & API Style Selection

#### Cursor / Keyset Pagination (`GET /api/v1/compliance-reports` & `GET /api/v1/projects`)

- **Chosen strategy:** **Keyset / Cursor Pagination** (over Offset/Limit pagination).
- **Rationale:**
  - Offset pagination (`OFFSET 10000 ROWS FETCH NEXT 20 ROWS`) degrades linearly on large SQL tables (`auditandcompliance.ComplianceReports`), violating `FF-07` (`p95 < 400 ms`), and produces duplicate or skipped items when new compliance evaluations are inserted while a user is paging through the dashboard.
  - Keyset pagination uses an indexed composite seek predicate `(UpdatedAtUtc, ComplianceReportId)` encoded inside an opaque Base64URL `cursor` token (e.g., `eyJ1IjoiMjAyNi0xMi0wNlQyMToxNTozMFoiLCJpZCI6ImQ0ZTVmNmE3In0`), giving `O(log N)` index seek performance and stable page boundaries.
- **Query Parameters (`GET /api/v1/compliance-reports`):**
  - `cursor` (optional `string`): Opaque Base64URL keyset token returned as `nextCursor` by the previous page. Omit for the first page.
  - `pageSize` (optional `integer`, default `20`, minimum `1`, **`maxPageSize = 100`**): Values `> 100` or `< 1` are rejected with `400 Bad Request` (`validation.contract_violation`).
  - **Filtering:** `projectId` (`uuid`), `status` (`Pending | Completed | Failed`), `wcagVersion` (`2.0 | 2.1 | 2.2`), `minScore` (`0..100`), `maxScore` (`0..100`).
  - **Sorting:** `sortBy` (`updatedAtUtc` default | `auditScore`), `sortOrder` (`desc` default | `asc`), always paired with deterministic tie-breaker `complianceReportId`.

#### Example Paginated JSON Response Envelope (`GET /api/v1/compliance-reports?projectId=7c9e6679-7425-40de-944b-e07fc1f90ae7&wcagVersion=2.2&pageSize=20`)

```json
{
  "items": [
    {
      "complianceReportId": "d4e5f6a7-8901-4bcd-8ef0-123456789abc",
      "projectId": "7c9e6679-7425-40de-944b-e07fc1f90ae7",
      "auditScopeId": "9cf56a07-082f-43d5-a153-4a49fa6509a7",
      "websiteUrl": "https://ready.example.com",
      "wcagVersion": "2.2",
      "status": "Completed",
      "auditScore": 92,
      "violationCount": 2,
      "aiRemediationSummary": "Add explicit focus-visible styles to secondary navigation links.",
      "failureReason": null,
      "updatedAtUtc": "2026-12-06T21:15:30Z"
    }
  ],
  "pageSize": 20,
  "hasNextPage": true,
  "nextCursor": "eyJ1cGRhdGVkQXRZdGMiOiIyMDI2LTEyLTA2VDIxOjE1OjMwWiIsImlkIjoiZDRlNWY2YTctODkwMS00YmNkLThlZjAtMTIzNDU2Nzg5YWJjIn0"
}
```

#### API Style Selection: When to Consider gRPC or GraphQL Instead of REST in AccessAudit

| API Style | Where It Fits in AccessAudit | Why Choose It Over Classic REST? | Why REST Remains Default Elsewhere |
|---|---|---|---|
| **REST (HTTP/JSON + OpenAPI 3.1)** *(Current Primary)* | Public and inter-service contracts (`ProjectManagement ↔ AuditAndCompliance`, `AccountAndBilling` billing endpoints). | Standard HTTP semantics (`201`/`202`/`204`, `Location`, `Idempotency-Key`, `Retry-After`), human-debuggable RFC 9457 errors, universal OpenAPI 3.1 linting (`FF-06`) and gateway caching. | N/A (default style). |
| **gRPC (HTTP/2 + Protobuf)** | 1) Internal ingestion stream from **External Headless Browser / DOM Scraper → `ProjectManagement`** sending multi-megabyte HTML DOM trees and binary PNG screenshots.<br>2) High-throughput internal worker scoring calls between **`ProjectManagement` / `AuditAndCompliance` scoring nodes**. | Binary Protobuf serialization eliminates JSON escaping/Base64 inflation on large DOM & screenshot payloads, supports client/bidirectional streaming, strict `.proto` contracts, and lower serialization latency for `FF-07`. | Harder to inspect in browser dev tools and less friendly for external SaaS integrations and HTTP proxy caching. |
| **GraphQL (BFF Aggregation Layer)** | Frontend **`InteractiveIssueDashboard`** web/mobile client querying combined views across `Project` metadata, selected `AuditScope` screenshots, `ComplianceReport` violations, and `Subscription` plan quotas. | Allows the frontend to request exact fields in a single round-trip and **exclude heavy `domSnapshot` fields** unless explicitly opened in the DOM inspector, preventing over-fetching and chatty N+1 REST calls. | Adds query-depth DoS risk, weakens standard HTTP status/caching semantics, and is unsuitable for command-heavy, idempotent service-to-service mutations. |

---

## Task 1 — Stage 2: Server-Side `Idempotency-Key` Execution Architecture

### 2.1 Selected Critical `POST` Operation

- **Operation:** `POST /api/v1/compliance-evaluations` (`operationId: evaluateAuditScope`)
- **Provider:** `AuditAndCompliance` (SQL schema `auditandcompliance`)
- **Caller:** `ProjectManagement` (`ExtractDomAndCaptureScreenshotsCommandHandler` → `IComplianceEvaluationPort` → `HttpComplianceClient`)
- **Why critical:** Each call instantiates a `ComplianceReport`, runs `IWcagScoringPolicy`, and invokes the billable External AI / LLM remediation provider. Network timeouts or retries without server-side idempotency would create duplicate `ComplianceReport` records and trigger duplicate LLM charges, violating `FF-07`. *(The identical mechanism protects `POST /api/v1/subscriptions/{subscriptionId}/payment-authorizations` inside `accountandbilling.IdempotentRequests`.)*

### 2.2 Four-Path Execution Sequence Diagram (`sequenceDiagram`)

```mermaid
sequenceDiagram
    autonumber
    participant Client as ProjectManagement<br/>(HttpComplianceClient)
    participant Api as AuditAndCompliance API<br/>(IdempotencyMiddleware / Handler)
    participant Store as auditandcompliance<br/>.IdempotentRequests
    participant Domain as EvaluateAuditScopeCommandHandler<br/>(ComplianceReport + IWcagScoringPolicy)
    participant Db as SQL Server<br/>(auditandcompliance schema)

    Client->>Api: POST /api/v1/compliance-evaluations<br/>Header: Idempotency-Key: K1<br/>Body: EvaluateAuditScopeRequest
    Api->>Api: Canonicalize JSON & compute<br/>RequestPayloadHash = SHA-256(body)
    Api->>Store: SELECT Status, RequestPayloadHash, ResponseStatusCode,<br/>ResponseLocation, ResponseBody<br/>WHERE IdempotencyKey = K1 AND EndpointRoute = 'POST /api/v1/compliance-evaluations'

    alt Path 1: New key (no existing record)
        Api->>Store: INSERT (Key=K1, Hash, Status='InProgress', ExpiresAtUtc=Now+24h)<br/>[Unique PK enforces race safety]
        Api->>Domain: Execute EvaluateAuditScopeCommand
        Domain-->>Api: ComplianceReport created (201 Created, Location, JSON payload)
        Api->>Db: BEGIN SQL TRANSACTION
        Api->>Db: INSERT auditandcompliance.ComplianceReports (...)
        Api->>Store: UPDATE Status='Completed', ResponseStatusCode=201,<br/>ResponseLocation='/api/v1/compliance-reports/{id}',<br/>ResponseBody=serializedJson, CompletedAtUtc=Now
        Api->>Db: COMMIT SQL TRANSACTION (atomic aggregate + idempotency record)
        Api-->>Client: HTTP 201 Created + Location + ComplianceEvaluationResult JSON
    else Path 2: Retry after success (Status = 'Completed' AND Hash matches)
        Note over Api,Domain: Domain logic & AI provider are NOT invoked again
        Api-->>Client: HTTP 201 Created (saved ResponseStatusCode)<br/>Header: Idempotent-Replayed: true<br/>Header: Location (saved) + saved ResponseBody JSON
    else Path 3: Parallel race (Status = 'InProgress' AND Hash matches)
        Note over Api: First request is still executing in flight
        Api-->>Client: HTTP 409 Conflict (application/problem+json)<br/>Header: Retry-After: 2<br/>errorCode: idempotency.request_in_progress
    else Path 4: Parameter swap (RequestPayloadHash mismatch)
        Note over Api: Same Idempotency-Key reused with different payload
        Api-->>Client: HTTP 422 Unprocessable Entity (application/problem+json)<br/>errorCode: idempotency.payload_mismatch
    end
```

> **Failure rollback invariant (transient `503` / `504`):** If `EvaluateAuditScopeCommand` fails with a transient infrastructure error (`503 Service Unavailable` or `504 Gateway Timeout`) before committing the transaction, the server **deletes or rolls back** the `InProgress` record rather than saving `503` as a terminal `Completed` response. This allows `ProjectManagement`'s Lab 6 Retry pipeline to safely re-submit with the exact same `Idempotency-Key`.

> **Reconciliation note with Lab 4 `FF-07`:** Lab 4 initially grouped both concurrent races and payload mismatches under `409 Conflict` (`compliance.idempotency_conflict`). Following Lab 5 RFC 9457 / IETF `Idempotency-Key` semantics, this specification separates them cleanly so automated resilience policies (`Lab 6`) can distinguish them without parsing free-text `detail`: **`409 Conflict` + `Retry-After`** (`idempotency.request_in_progress`) represents a transient in-flight race (conditionally retriable after `Retry-After`), whereas **`422 Unprocessable Entity`** (`idempotency.payload_mismatch`) represents a deterministic client programming error (never retried).

### 2.3 `IdempotentRequests` Data Model (Co-located in Aggregate Schema)

To satisfy **`FF-05`** (strict microservice schema autonomy) and **single-transaction atomicity** with `auditandcompliance.ComplianceReports`, the `IdempotentRequests` table lives in the **same SQL Server database and `auditandcompliance` schema** as the `ComplianceReport` aggregate (and each other service that accepts idempotent `POST`s owns its own `<schema>.IdempotentRequests` table).

```sql
CREATE TABLE auditandcompliance.IdempotentRequests
(
    IdempotencyKey      UNIQUEIDENTIFIER    NOT NULL,
    EndpointRoute       NVARCHAR(200)       NOT NULL,
    RequestPayloadHash  CHAR(64)            NOT NULL, -- Lowercase hex SHA-256 of canonical JSON body
    Status              NVARCHAR(16)        NOT NULL, -- 'InProgress' | 'Completed'
    ResponseStatusCode  INT                 NULL,     -- Populated atomically on 'Completed' (e.g., 201, 200, 202)
    ResponseContentType NVARCHAR(100)       NULL,     -- e.g., 'application/json'
    ResponseLocation    NVARCHAR(2048)      NULL,     -- Preserved Location header for 201/202 replays
    ResponseBody        NVARCHAR(MAX)       NULL,     -- Exact serialized JSON response payload
    CreatedAtUtc        DATETIMEOFFSET(7)   NOT NULL,
    CompletedAtUtc      DATETIMEOFFSET(7)   NULL,
    ExpiresAtUtc        DATETIMEOFFSET(7)   NOT NULL, -- TTL = CreatedAtUtc + 24 hours

    CONSTRAINT PK_IdempotentRequests PRIMARY KEY CLUSTERED (IdempotencyKey, EndpointRoute),
    CONSTRAINT CK_IdempotentRequests_Status CHECK (Status IN ('InProgress', 'Completed'))
);

CREATE NONCLUSTERED INDEX IX_IdempotentRequests_ExpiresAtUtc
    ON auditandcompliance.IdempotentRequests (ExpiresAtUtc);
```

| Column | SQL Data Type | Constraint / Key | Purpose |
|---|---|---|---|
| `IdempotencyKey` | `UNIQUEIDENTIFIER` | Part 1 of `PK_IdempotentRequests` | Client-supplied UUID from the `Idempotency-Key` HTTP header. |
| `EndpointRoute` | `NVARCHAR(200)` | Part 2 of `PK_IdempotentRequests` | Scopes key uniqueness per operation (e.g., `POST /api/v1/compliance-evaluations`). |
| `RequestPayloadHash` | `CHAR(64)` | `NOT NULL` | SHA-256 hex digest of the canonicalized request body; detects parameter swaps (Path 4). |
| `Status` | `NVARCHAR(16)` | `CHECK IN ('InProgress', 'Completed')` | Distinguishes in-flight race (Path 3 → `409`) from replayable terminal state (Path 2 → `Idempotent-Replayed: true`). |
| `ResponseStatusCode` | `INT` | `NULL` while `InProgress` | Original terminal HTTP status (`200`, `201`, `202`) replayed verbatim on retry. |
| `ResponseContentType` | `NVARCHAR(100)` | `NULL` while `InProgress` | Original `Content-Type` header (`application/json`). |
| `ResponseLocation` | `NVARCHAR(2048)` | `NULL` if not `201`/`202` | Preserves the `Location` header on replayed `201 Created` / `202 Accepted` responses. |
| `ResponseBody` | `NVARCHAR(MAX)` | `NULL` while `InProgress` | Serialized response JSON stored atomically in the same SQL transaction as `ComplianceReport`. |
| `CreatedAtUtc` | `DATETIMEOFFSET(7)` | `NOT NULL` | Insertion timestamp; also supports stale-lock recovery if a worker crashes while `InProgress` (`> 60 s`). |
| `CompletedAtUtc` | `DATETIMEOFFSET(7)` | `NULL` while `InProgress` | Timestamp when the transaction committed. |
| `ExpiresAtUtc` | `DATETIMEOFFSET(7)` | Indexed (`IX_IdempotentRequests_ExpiresAtUtc`) | **TTL = 24 hours** (minimum retention per `openapi-audit-and-compliance.yaml`); expired records are purged by a periodic cleanup job. |

### 2.4 Client-Side Key Generation Rule (Mandatory Rule for AI Agents & Contributors)

> **MANDATORY RULE — Deterministic `Idempotency-Key` Placement:**
> 1. In `ProjectManagement`, the `Idempotency-Key` UUID **MUST be created once in the Application Layer command handler** (e.g., `ExtractDomAndCaptureScreenshotsCommandHandler` or derived deterministically from the persisted `AuditScopeId` / outbox command ID) **before** calling `IComplianceEvaluationPort.EvaluateAuditScopeAsync(..., Guid idempotencyKey, CancellationToken ct)`.
> 2. In `AccountAndBilling`, the `Idempotency-Key` UUID **MUST be created once in `ProcessSubscriptionPaymentCommandHandler`** (or received from the caller's checkout command) **before** invoking `IPaymentGatewayPort.AuthorizeSubscriptionChargeAsync(..., Guid idempotencyKey, CancellationToken ct)`.
> 3. **FORBIDDEN:** Never call `Guid.NewGuid()` inside `HttpComplianceClient`, `HttpPaymentGatewayAdapter`, a `DelegatingHandler`, or any delegate executed inside a Polly `Retry` loop.
>
> **Why:** If `Guid.NewGuid()` runs inside the `Retry` loop, every retry attempt after a network timeout sends a **brand-new `Idempotency-Key`**. The server treats every retry as **Path 1 (New key)** instead of **Path 2 (Retry after success)**, bypassing deduplication completely and creating duplicate `ComplianceReport` aggregates, duplicate LLM charges, or double credit-card charges (`FF-07` violation).

---

## Task 2 — IETF RFC 9457 (`Problem Details`) Standard & Complete Error Mapping Matrix

### 3.1 Avoiding the Three Anti-Patterns via Central `IExceptionHandler`

AccessAudit enforces a strict **zero `try-catch` in controllers and CQRS handlers** policy:

1. **Avoided Anti-pattern 1 ("Everything is `400 Bad Request` in controller `try-catch`"):** Mixing missing resources (`404`), business invariant violations (`422`), concurrent races (`409`), and downstream outages (`503`/`504`) into `400` breaks API clients and prevents Lab 6 Polly pipelines from retrying transient failures.
2. **Avoided Anti-pattern 2 ("Lying `200 OK` with `isSuccess: false`"):** Returning HTTP `200` on failure blinds API Gateways, OpenTelemetry metrics, and Lab 6 Circuit Breakers, which assume the service is healthy and never trip or retry.
3. **Avoided Anti-pattern 3 ("Raw `500 Internal Server Error` + stack trace leak"):** Unhandled domain exceptions leaking SQL/file paths trigger false P1 SRE pages for normal user errors (e.g., submitting WCAG `"3.0"`).

All exception-to-HTTP translation lives in one centralized ASP.NET Core `IExceptionHandler` (`DomainExceptionHandler`) per service. *(Implementation note: `src/Services/ProjectManagement/AccessAudit.ProjectManagement.Presentation/Infrastructure/DomainExceptionHandler.cs` already centralizes domain exceptions into `application/problem+json` without controller `try-catch` blocks; in the next code iteration it should be aligned to emit `type: "https://accessaudit.local/errors/{errorCode}"`, `errorCode` alongside/replacing `code`, and W3C `traceId`.)*

### 3.2 Anatomy of AccessAudit RFC 9457 (`application/problem+json`)

Every error response (`400`, `404`, `409`, `422`, `503`, `504`) MUST return `Content-Type: application/problem+json` with the following members:

| JSON Field | Required? | Role per IETF RFC 9457 | AccessAudit Convention |
|---|---|---|---|
| `type` | Yes | URI reference identifying the problem type | `https://accessaudit.local/errors/{errorCode}` (e.g., `https://accessaudit.local/errors/audit.unsupported_wcag_version`) |
| `title` | Yes | Short, constant human-readable summary for the `type` | Fixed category title per `errorCode` (e.g., `"Unsupported WCAG version"`) |
| `status` | Yes | Numeric HTTP status code (preserved across proxies) | Exact status from the mapping matrix: `400`, `404`, `409`, `422`, `503`, `504` |
| `detail` | Yes | Human-readable explanation specific to this occurrence | Message from `DomainException.Message` (safe diagnostic values, zero stack traces or secrets) |
| `instance` | Yes | URI reference identifying the specific failing request/resource | Called HTTP path, e.g., `"/api/v1/compliance-evaluations"` |
| `errorCode` *(Extension)* | Yes | Machine-readable stable code for clients & ACL adapters | Exact `DomainException.Code` (or integration/idempotency code), e.g., `"audit.unsupported_wcag_version"` |
| `traceId` *(Extension)* | Yes | Distributed tracing correlation ID (Jaeger / OpenTelemetry) | W3C `traceContext` ID (`Activity.Current?.Id`), e.g., `"00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01"` |
| `errors` *(Extension)* | Only for `400` | Dictionary grouping input validation errors by DTO field | Object mapping JSON field names to string arrays (e.g., `{ "websiteUrl": ["..."] }`) |

### 3.3 Decision Tree for HTTP Status Code & `Retry` Policy

```mermaid
flowchart TD
    Start["Exception or Failure Caught"] --> Q1{"Malformed JSON, invalid UUID,<br/>missing Idempotency-Key, or<br/>OpenAPI schema / VO syntax error?"}
    Q1 -->|Yes| S400["HTTP 400 Bad Request<br/>errorCode: validation.* / project.invalid_website_url<br/>Include 'errors' dict<br/>IsRetriable: NO"]
    Q1 -->|No| Q2{"Target aggregate or resource<br/>missing in DB?"}
    Q2 -->|Yes| S404["HTTP 404 Not Found<br/>errorCode: *.not_found<br/>IsRetriable: NO"]
    Q2 -->|No| Q3{"Concurrent race?<br/>(Idempotency InProgress or<br/>concurrent state reconciliation)"}
    Q3 -->|Yes| S409["HTTP 409 Conflict<br/>Header: Retry-After<br/>errorCode: idempotency.request_in_progress /<br/>compliance.reconciliation_pending<br/>IsRetriable: ONLY RACE after Retry-After"]
    Q3 -->|No| Q4{"Domain business invariant violated<br/>or Idempotency payload mismatch?"}
    Q4 -->|Yes| S422["HTTP 422 Unprocessable Entity<br/>errorCode: audit.* / project.invalid_audit_transition /<br/>billing.card_declined / idempotency.payload_mismatch<br/>IsRetriable: NO"]
    Q4 -->|No| Q5{"Upstream/AI/Gateway timeout<br/>vs Service/Circuit unavailable?"}
    Q5 -->|Upstream timeout| S504["HTTP 504 Gateway Timeout<br/>errorCode: compliance.upstream_timeout<br/>IsRetriable: YES (with Idempotency-Key)"]
    Q5 -->|Unavailable / Circuit Open| S503["HTTP 503 Service Unavailable<br/>Header: Retry-After<br/>errorCode: *.service_unavailable /<br/>billing.payment_gateway_unavailable<br/>IsRetriable: YES (with Idempotency-Key)"]
```

### 3.4 Complete Exception Mapping Matrix (Domain & Integration Exceptions → RFC 9457)

Every Lab 2/3/4/5 domain and integration exception in AccessAudit maps deterministically as follows. The **`IsRetriable`** column is the single source of truth for Lab 6 (`docs/architecture/resilience-policies.md`) `ShouldHandle` predicates:
- **`400` / `404` / `422`** $\rightarrow$ **Nie ponawiać (`No`)** — excluded from Retry and Circuit Breaker failure counting.
- **`409`** $\rightarrow$ **Tylko race po `Retry-After` (`Conditional`)** — retry only for transient in-flight lock/reconciliation races (`idempotency.request_in_progress`, `compliance.reconciliation_pending`) honoring `Retry-After` and keeping the same `Idempotency-Key`.
- **`503` / `504`** $\rightarrow$ **Ponawiać z `Idempotency-Key` (`Yes`)** — retried with Exponential Backoff + Jitter using the exact same `Idempotency-Key` (for payments, reconcile first via `GetChargeStatusAsync`).

| Exception / Failure Source | Owning Service | `status` | `errorCode` | `type` (`https://accessaudit.local/errors/{errorCode}`) | `title` | `detail` (Example / Source) | `instance` (Example) | Extensions / Headers (`traceId` always required) | `IsRetriable` |
|---|---|---|---|---|---|---|---|---|---|
| OpenAPI contract / DTO validation failure (`additionalProperties: false`, missing `Idempotency-Key`, bad `pageSize`) | All Services | `400` | `validation.contract_violation` | `https://accessaudit.local/errors/validation.contract_violation` | Input contract validation error | One or more request fields violate the OpenAPI 3.1 input contract. | `/api/v1/compliance-evaluations` | `traceId`, **`errors`** (field map) | **No** (400 — nie ponawiać) |
| `InvalidWebsiteUrlException` *(Lab 2 VO `WebsiteUrl`)* | `ProjectManagement`, `AuditAndCompliance` | `400` | `project.invalid_website_url` | `https://accessaudit.local/errors/project.invalid_website_url` | Invalid website URL format | `Website URL must be an absolute HTTP or HTTPS address with a host.` | `/api/v1/projects` | `traceId`, `errors` (`websiteUrl`) | **No** (400 — nie ponawiać) |
| `InvalidProjectIdException` *(Lab 2 ID `ProjectId`)* | `ProjectManagement` | `400` | `audit.invalid_project_id` | `https://accessaudit.local/errors/audit.invalid_project_id` | Invalid project identifier | `A screen capture must refer to a non-empty project identifier.` | `/api/v1/projects/00000000-0000-0000-0000-000000000000/dom-captures` | `traceId`, `errors` (`projectId`) | **No** (400 — nie ponawiać) |
| `InvalidReportIdException` / invalid path UUID | `AuditAndCompliance` | `400` | `compliance.invalid_report_id` | `https://accessaudit.local/errors/compliance.invalid_report_id` | Invalid compliance report identifier | `Path parameter complianceReportId must be a valid UUID.` | `/api/v1/compliance-reports/not-a-uuid` | `traceId`, `errors` (`complianceReportId`) | **No** (400 — nie ponawiać) |
| `InvalidCurrencyException` *(Lab 2 VO `MoneyAmount`)* | `AccountAndBilling` | `400` | `billing.invalid_currency` | `https://accessaudit.local/errors/billing.invalid_currency` | Invalid monetary amount or currency | `Amount must be >= 0 and currency must be a 3-letter ISO-4217 code.` | `/api/v1/subscriptions/{id}/payment-authorizations` | `traceId`, `errors` (`amount`, `currency`) | **No** (400 — nie ponawiać) |
| `ProjectNotFoundException` *(Lab 2)* | `ProjectManagement` | `404` | `project.not_found` | `https://accessaudit.local/errors/project.not_found` | Project not found | `Project '{projectId}' was not found.` | `/api/v1/projects/{projectId}` | `traceId` | **No** (404 — nie ponawiać) |
| `ComplianceReportNotFoundException` | `AuditAndCompliance` | `404` | `compliance.report_not_found` | `https://accessaudit.local/errors/compliance.report_not_found` | Compliance report not found | `ComplianceReport '{complianceReportId}' was not found.` | `/api/v1/compliance-reports/{complianceReportId}` | `traceId` | **No** (404 — nie ponawiać) |
| `ComplianceScopeNotFoundException` | `AuditAndCompliance` | `404` | `compliance.scope_not_found` | `https://accessaudit.local/errors/compliance.scope_not_found` | Audit scope not found | `AuditScope '{auditScopeId}' could not be resolved.` | `/api/v1/compliance-evaluations` | `traceId` | **No** (404 — nie ponawiać) |
| `SubscriptionNotFoundException` | `AccountAndBilling` | `404` | `billing.subscription_not_found` | `https://accessaudit.local/errors/billing.subscription_not_found` | Subscription not found | `Subscription '{subscriptionId}' was not found.` | `/api/v1/subscriptions/{subscriptionId}/payment-authorizations` | `traceId` | **No** (404 — nie ponawiać) |
| `IdempotencyInProgressException` *(Path 3 parallel race)* | All Services | `409` | `idempotency.request_in_progress` | `https://accessaudit.local/errors/idempotency.request_in_progress` | Idempotent request already in progress | `A request with this Idempotency-Key is currently being processed; retry after the indicated interval.` | `/api/v1/compliance-evaluations` | `traceId`, Header `Retry-After: 2` | **Conditional** (409 — tylko race po `Retry-After`, z tym samym `Idempotency-Key`) |
| `ComplianceReconciliationPendingException` *(Concurrent write/read race)* | `AuditAndCompliance` | `409` | `compliance.reconciliation_pending` | `https://accessaudit.local/errors/compliance.reconciliation_pending` | Compliance report state is being reconciled | `Report scoring is finalizing concurrently; retry shortly.` | `/api/v1/compliance-reports/{complianceReportId}` | `traceId`, Header `Retry-After: 2` | **Conditional** (409 — tylko race po `Retry-After`) |
| `UnsupportedWcagVersionException` *(Lab 2 VO `WcagVersion`)* | `ProjectManagement`, `AuditAndCompliance` | `422` | `audit.unsupported_wcag_version` | `https://accessaudit.local/errors/audit.unsupported_wcag_version` | Unsupported WCAG version | `Supported WCAG versions are 2.0, 2.1 and 2.2.` | `/api/v1/compliance-evaluations` | `traceId` | **No** (422 — nie ponawiać) |
| `EmptyDomException` *(Lab 2 `AuditScope`)* | `ProjectManagement`, `AuditAndCompliance` | `422` | `audit.empty_dom` | `https://accessaudit.local/errors/audit.empty_dom` | Empty DOM snapshot violation | `A screen capture must contain a non-empty DOM.` | `/api/v1/projects/{projectId}/dom-captures` | `traceId` | **No** (422 — nie ponawiać) |
| `InvalidProjectAuditTransitionException` *(Lab 2 `Project` state machine)* | `ProjectManagement` | `422` | `project.invalid_audit_transition` | `https://accessaudit.local/errors/project.invalid_audit_transition` | Invalid project audit state transition | `Cannot change audit state from {currentState} to {requestedState}.` | `/api/v1/projects/{projectId}/audit-completion` | `traceId` | **No** (422 — nie ponawiać) |
| `InvalidAuditScoreException` *(Lab 2 VO `AuditScore`)* | `AuditAndCompliance` | `422` | `compliance.invalid_audit_score` | `https://accessaudit.local/errors/compliance.invalid_audit_score` | Invalid WCAG audit score | `AuditScore must be within the inclusive range 0 to 100.` | `/api/v1/compliance-evaluations` | `traceId` | **No** (422 — nie ponawiać) |
| `CurrencyMismatchException` *(Lab 2 VO `MoneyAmount`)* | `AccountAndBilling` | `422` | `billing.currency_mismatch` | `https://accessaudit.local/errors/billing.currency_mismatch` | Currency mismatch business rule violation | `Cannot combine MoneyAmount values with different ISO-4217 currencies.` | `/api/v1/subscriptions/{subscriptionId}/payment-authorizations` | `traceId` | **No** (422 — nie ponawiać) |
| `CardDeclinedException` *(Lab 2/3 ACL `Subscription`)* | `AccountAndBilling` | `422` | `billing.card_declined` | `https://accessaudit.local/errors/billing.card_declined` | Payment card declined | `The credit card was declined by the payment gateway.` | `/api/v1/subscriptions/{subscriptionId}/payment-authorizations` | `traceId` | **No** (422 — nie ponawiać) |
| `IdempotencyPayloadMismatchException` *(Path 4 parameter swap)* | All Services | `422` | `idempotency.payload_mismatch` | `https://accessaudit.local/errors/idempotency.payload_mismatch` | Idempotency key payload mismatch | `The Idempotency-Key was already used with a different request payload hash.` | `/api/v1/compliance-evaluations` | `traceId` | **No** (422 — nie ponawiać) |
| `ComplianceReportPolicyRestrictedException` | `AuditAndCompliance` | `422` | `compliance.report_policy_restricted` | `https://accessaudit.local/errors/compliance.report_policy_restricted` | Report restricted by compliance policy | `Report is quarantined due to corrupted DOM snapshot metadata.` | `/api/v1/compliance-reports/{complianceReportId}` | `traceId` | **No** (422 — nie ponawiać) |
| `ComplianceServiceUnavailableException` / Polly `BrokenCircuitException` | `AuditAndCompliance`, `ProjectManagement` | `503` | `compliance.service_unavailable` | `https://accessaudit.local/errors/compliance.service_unavailable` | Compliance engine temporarily unavailable | `Scoring worker or AI remediation provider is temporarily unavailable; retry safely with the same Idempotency-Key.` | `/api/v1/compliance-evaluations` | `traceId`, Header `Retry-After: 15` | **Yes** (503 — ponawiać z `Idempotency-Key`, Backoff + Jitter) |
| `PaymentGatewayUnavailableException` *(Lab 3 ACL `PG_ERR_CODE=91` / HTTP 503)* | `AccountAndBilling` | `503` | `billing.payment_gateway_unavailable` | `https://accessaudit.local/errors/billing.payment_gateway_unavailable` | Payment gateway temporarily unavailable | `External payment gateway is unavailable; reconcile charge status via GetChargeStatusAsync before retrying.` | `/api/v1/subscriptions/{subscriptionId}/payment-authorizations` | `traceId`, Header `Retry-After: 15` | **Yes** (503 — po uzgodnieniu statusu ponawiać z tym samym `Idempotency-Key`) |
| `UpstreamTimeoutException` / `AiProviderTimeoutException` / `TimeoutRejectedException` | `AuditAndCompliance`, `ProjectManagement` | `504` | `compliance.upstream_timeout` | `https://accessaudit.local/errors/compliance.upstream_timeout` | Upstream compliance dependency timed out | `Downstream scoring or AI provider exceeded the configured attempt timeout; retry with the same Idempotency-Key.` | `/api/v1/compliance-evaluations` | `traceId` | **Yes** (504 — ponawiać z `Idempotency-Key`, Backoff + Jitter) |

---

### 3.5 Two Model Examples of `application/problem+json` Payloads

#### Example A — Domain Invariant Violation (`HTTP 422 Unprocessable Entity`, `IsRetriable = No`)

`ProjectManagement` (or an API client) submits a syntactically valid JSON payload to `POST /api/v1/compliance-evaluations`, but requests an unsupported WCAG standard `"3.0"`, violating Lab 2 invariant **`PM-2`** (`UnsupportedWcagVersionException`):

```http
HTTP/1.1 422 Unprocessable Entity
Content-Type: application/problem+json

{
  "type": "https://accessaudit.local/errors/audit.unsupported_wcag_version",
  "title": "Unsupported WCAG version",
  "status": 422,
  "detail": "Supported WCAG versions are 2.0, 2.1 and 2.2. Attempted version: '3.0'.",
  "instance": "/api/v1/compliance-evaluations",
  "errorCode": "audit.unsupported_wcag_version",
  "traceId": "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01"
}
```

#### Example B — OpenAPI 3.1 Input Contract Validation Error (`HTTP 400 Bad Request`, `IsRetriable = No`, with `errors` Dictionary)

A caller sends a request to `POST /api/v1/compliance-evaluations` with a schemeless URL (`websiteUrl: "example.com"`), an empty `domSnapshot`, and an unknown extra property (`additionalProperties: false`):

```http
HTTP/1.1 400 Bad Request
Content-Type: application/problem+json

{
  "type": "https://accessaudit.local/errors/validation.contract_violation",
  "title": "Input contract validation error",
  "status": 400,
  "detail": "One or more request fields do not meet the constraints of the OpenAPI 3.1 specification.",
  "instance": "/api/v1/compliance-evaluations",
  "errorCode": "validation.contract_violation",
  "traceId": "00-8a1b2c3d4e5f60718293a4b5c6d7e8f9-1122334455667788-01",
  "errors": {
    "websiteUrl": [
      "Website URL must be an absolute HTTP or HTTPS address matching ^https?://[^\\s/$.?#][^\\s]*$."
    ],
    "domSnapshot": [
      "The domSnapshot field must have a minimum length of 1 non-whitespace character."
    ]
  }
}
```

---

### 3.6 Propagation and Translation of `ProblemDetails` Between AccessAudit Microservices

When `ProjectManagement` calls `AuditAndCompliance` over HTTP (`POST /api/v1/compliance-evaluations`), `HttpComplianceClient` (`AccessAudit.ProjectManagement.Infrastructure.Clients`) never swallows the response body or throws a raw `HttpRequestException`. It deserializes the RFC 9457 `ProblemDetails` payload, extracts `status`, `errorCode`, `detail`, and W3C `traceId`, and acts according to the `IsRetriable` matrix (connecting Lab 5 directly to Lab 6):

```mermaid
sequenceDiagram
    autonumber
    participant Caller as Client / Dashboard UI
    participant PM as ProjectManagement<br/>(Presentation + Application)
    participant Adapter as HttpComplianceClient<br/>(ProjectManagement.Infrastructure<br/>+ Polly Lab 6 Pipeline)
    participant AC as AuditAndCompliance.Presentation<br/>(DomainExceptionHandler)

    Caller->>PM: POST /api/v1/projects/{id}/dom-captures<br/>Header: traceparent: 00-4bf92f...<br/>Header: Idempotency-Key: K1
    PM->>PM: ExtractDom() -> state = DomExtracted<br/>Create/reuse fixed Idempotency-Key = K1
    PM->>Adapter: IComplianceEvaluationPort.EvaluateAuditScopeAsync(scope, K1)
    Adapter->>AC: POST /api/v1/compliance-evaluations<br/>Header: Idempotency-Key: K1<br/>Header: traceparent: 00-4bf92f...

    alt Scenario A: Deterministic business error (HTTP 422, IsRetriable = No)
        AC-->>Adapter: HTTP 422 application/problem+json<br/>type: https://accessaudit.local/errors/audit.unsupported_wcag_version<br/>errorCode: audit.unsupported_wcag_version, traceId: 00-4bf92f...
        Note over Adapter: Adapter deserializes ProblemDetails.<br/>422 is excluded from ShouldHandle (NO RETRY, NO Circuit Breaker trip).<br/>Translates to local UnsupportedWcagVersionException.
        Adapter-->>PM: Throws local UnsupportedWcagVersionException
        PM-->>Caller: HTTP 422 application/problem+json (via PM DomainExceptionHandler)<br/>errorCode: audit.unsupported_wcag_version, SAME traceId: 00-4bf92f...
    else Scenario B: Transient outage (HTTP 503 / 504, IsRetriable = Yes)
        AC-->>Adapter: HTTP 503 application/problem+json<br/>Header: Retry-After: 15<br/>errorCode: compliance.service_unavailable, traceId: 00-4bf92f...
        Note over Adapter: Adapter deserializes ProblemDetails.<br/>503 matches ShouldHandle -> Lab 6 Retry (Backoff + Jitter)<br/>with SAME Idempotency-Key: K1. If exhausted/circuit open -> Fallback.
        Adapter-->>PM: Throws ComplianceServiceUnavailableException (RetryAfter = 15s)
        PM-->>Caller: HTTP 503 application/problem+json + Retry-After: 15<br/>Project stays in DomExtracted (no fake AuditCompleted)<br/>errorCode: compliance.service_unavailable, SAME traceId: 00-4bf92f...
    end
```

#### Key Architectural Benefits

1. **End-to-end W3C `traceId` correlation:** A single `traceId` propagates from the frontend through `ProjectManagement` into `AuditAndCompliance` and back inside the RFC 9457 `ProblemDetails` envelope, allowing engineers to locate the full distributed span tree in Jaeger / OpenTelemetry immediately.
2. **Strict microservice isolation (`FF-05`):** `HttpComplianceClient` translates the upstream JSON `ProblemDetails` into `ProjectManagement`-local exceptions using `errorCode`, never referencing `AuditAndCompliance` domain exception classes.
3. **Zero `try-catch` boilerplate:** Both microservices rely solely on their centralized `DomainExceptionHandler : IExceptionHandler`, generated directly from Section 3.4's mapping matrix.

---

## Definition of Done — Lab 5 Checklist

- [x] **State machine consistency:** 14 REST endpoints across `ProjectManagement`, `AuditAndCompliance`, and `AccountAndBilling` map Lab 2 `stateDiagram-ProjectAudit.md` transitions with noun-based intention sub-resources (no anemic aggregate `PUT`), using 4 distinct `2xx` codes (`200`, `201` + `Location`, `202` + `Location`, `204`).
- [x] **Collection pagination & API styles:** Keyset/Cursor pagination defined for `GET /api/v1/compliance-reports` (`maxPageSize = 100`, filters, sort order, JSON envelope `items`/`pageSize`/`hasNextPage`/`nextCursor`), plus gRPC and GraphQL trade-off guidance for AccessAudit.
- [x] **Server-side `Idempotency-Key` architecture:** 4-path Mermaid `sequenceDiagram` (`New`, `Replay`, `InProgress 409 + Retry-After`, `Mismatch 422`), `auditandcompliance.IdempotentRequests` SQL schema (same DB/schema, 24 h TTL), and mandatory client-side key generation rule before the `Retry` loop.
- [x] **RFC 9457 (`ProblemDetails`) error catalog:** Complete mapping matrix for all AccessAudit domain and integration exceptions using `https://accessaudit.local/errors/{errorCode}`, required `traceId`, `errors` for `400`, explicit `IsRetriable` column, decision tree, 2 model JSON payloads (422 & 400), and cross-microservice `ProblemDetails` propagation sequence diagram.
- [x] **Contract synchronization:** Fully synchronized with `docs/contracts/openapi-audit-and-compliance.yaml` (`v1.1.0`) and `docs/architecture/resilience-policies.md`.
