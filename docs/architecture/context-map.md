# AccessAudit — Lab 3: Strategic Domain Design

## Scope and Traceability

This document covers Lab 3 Task 1 (Stages 1–3) for the **WCAG AccessAudit System** repository. All contexts, aggregates, Value Objects, domain events, and invariants are derived directly from the team's Event Storming board, Lab 2 tactical artifacts (`docs/architecture/aggregates-and-invariants.md`, `docs/architecture/stateDiagram-ProjectAudit.md`), and the three microservices under `src/Services/`:

- `src/Services/ProjectManagement` (`AccessAudit.ProjectManagement.*`)
- `src/Services/AuditAndCompliance` (`AccessAudit.AuditAndCompliance.*`)
- `src/Services/AccountAndBilling` (`AccessAudit.AccountAndBilling.*`)

---

## Stage 1 — Subdomain Classification and Bounded Context Canvas

### 1.1 Subdomain Classification

| Context | Classification (Core / Supporting / Generic) | Main aggregates (from Lab 2) | Business justification | Module microarchitecture |
|---|---|---|---|---|
| **ProjectManagement** | **Core** | `Project` (aggregate root), `AuditScope` (child entity) | Orchestrates the end-to-end WCAG audit lifecycle (`Registered → DomExtracted → AuditCompleted / AuditFailed`), manages captured DOM/screenshot scopes, and powers the `InteractiveIssueDashboard` that turns raw scans into an actionable developer workflow—directly driving product adoption and retention. | **Rich Domain Model + Hexagonal / Clean Architecture**: Aggregate methods, Value Objects (`WebsiteUrl`, `WcagVersion`), and state transitions protect audit lifecycle invariants independently of EF Core persistence and HTTP controllers. |
| **AuditAndCompliance** | **Core** | `ComplianceReport` (aggregate root) | Primary algorithmic differentiator of AccessAudit: evaluates DOM structures against selectable WCAG 2.0/2.1/2.2 standards via pluggable `IWcagScoringPolicy` strategies, computes bounded `AuditScore` (0–100) ratings, and generates AI-assisted remediation recommendations that generic accessibility linters cannot match. | **Rich Domain Model + Hexagonal / Clean Architecture**: Domain scoring strategies (`IWcagScoringPolicy`) and `AuditScore` invariants must remain pure and isolated from AI/LLM provider SDKs and storage infrastructure. |
| **AccountAndBilling** | **Generic** | `Subscription` (aggregate root) | Recurring SaaS subscription management, card charging, and user authentication are solved commodity problems offered by third-party payment gateways and OIDC identity providers rather than AccessAudit's competitive edge. | **Transaction Script / Active Record + Anti-Corruption Layer**: Straightforward subscription activation (`Pending → Active`) does not require a deep domain model, while an ACL shields `Subscription` and `MoneyAmount` from raw payment gateway payloads and sensitive cardholder data. |

---

### 1.2 Bounded Context Canvas — `ProjectManagement` (Core)

| Canvas Field | Specification |
|---|---|
| **Name and purpose** | **ProjectManagement**: Register target websites, configure WCAG audit perimeters, ingest captured DOM snapshots and screenshot references, enforce the Project Audit lifecycle state machine, and project the `InteractiveIssueDashboard` for developers. |
| **Strategic classification** | **Core**: Owns the interactive WCAG audit workflow and lifecycle invariants that convert automated compliance scans into repeatable developer remediation cycles. |
| **Business rules (Lab 2 invariants)** | Rules `PM-1`–`PM-6` below, derived from `docs/architecture/aggregates-and-invariants.md` and `docs/architecture/stateDiagram-ProjectAudit.md` and enforced inside `Project` and `AuditScope`. |
| **Incoming commands** | `RegisterWebsite`, `SelectAuditParameters`, `ExtractDomAndCaptureScreenshots`, `CompleteAudit`, `FailAudit`, `DeleteProject` (exposed via `IProjectManagementService` and `ProjectsController`). |
| **Incoming queries** | `GetProject`, `GetProjects`, `GetScope`, `GetDashboard` (returning `ProjectDto`, `AuditScopeDto`, `InteractiveIssueDashboardDto`). |
| **Incoming integration events** | `ComplianceReportGenerated`, `ComplianceEvaluationFailed` (from `AuditAndCompliance`); `SubscriptionActivated`, `SubscriptionSuspended` (from `AccountAndBilling`). |
| **Outgoing domain & integration events** | Domain events raised by `Project` / `AuditScope`: `AddedAProject`, `SelectedAuditPerimeter`, `ScrapedProjectDataAndTookScreenshots`. Outgoing versioned integration events: `AuditScopeCaptured` (triggers evaluation), `ProjectAuditCompleted`, `ProjectAuditFailed`. |
| **Dependencies** | **AuditAndCompliance** (upstream HTTP OpenAPI contract `docs/contracts/openapi-audit-and-compliance.yaml` + compliance events to populate `InteractiveIssueDashboard`); **AccountAndBilling** (upstream subscription entitlement contract to gate audit execution); **External Headless Browser / DOM Scraper** (supplies captured DOM HTML and screenshot paths). |

#### Ubiquitous Language (`ProjectManagement`)

| Term | Meaning in `ProjectManagement` |
|---|---|
| **Project** | Aggregate root (`ProjectId`) representing a registered website audited for WCAG accessibility, owning its `WebsiteUrl`, selected `WcagVersion`, `ProjectAuditState`, and child `AuditScope` captures. |
| **AuditScope** | Child entity (`AuditScopeId`) owned by `Project` that stores an extracted non-empty DOM snapshot, immutable screenshot references, and capture timestamp. |
| **WebsiteUrl** | Immutable Value Object validating an absolute `http://` or `https://` URI with a non-empty host; provides non-mutating `ToHttps()`. |
| **WcagVersion** | Immutable Value Object restricting compliance perimeters strictly to `"2.0"`, `"2.1"`, or `"2.2"`; provides non-mutating `UpgradeToLatest()`. |
| **ProjectAuditState** | Lifecycle enum (`Registered → DomExtracted → AuditCompleted \| AuditFailed`) governing valid audit transitions. |
| **InteractiveIssueDashboard** | Read-model projection (`InteractiveIssueDashboardDto`) combining project state, captured `AuditScope` screens, and compliance findings supplied by `AuditAndCompliance`. |
| **AddedAProject** | Domain event emitted when a website passes `WebsiteUrl` validation and a new `Project` aggregate is instantiated. |
| **SelectedAuditPerimeter** | Domain event emitted when a supported `WcagVersion` is selected for a registered `Project`. |
| **ScrapedProjectDataAndTookScreenshots** | Domain event emitted when a valid `AuditScope` with non-empty DOM and screenshot references is recorded for a `Project`. |

#### Business Rules and Lab 2 Invariant Traceability

| ID | Aggregate / Owner | Rule | Lab 2 Source & Exception |
|---|---|---|---|
| **PM-1** | `Project` / `WebsiteUrl` | Project registration requires a non-empty absolute `http://` or `https://` URL with a valid host. | `aggregates-and-invariants.md`, `stateDiagram-ProjectAudit.md` → `InvalidWebsiteUrlException` (`project.invalid_website_url`) |
| **PM-2** | `Project` / `WcagVersion` | Audit perimeter version must strictly match `"2.0"`, `"2.1"`, or `"2.2"`; unsupported versions (e.g., `"3.0"`) are rejected without mutating state or emitting events. | `aggregates-and-invariants.md`, `stateDiagram-ProjectAudit.md` → `UnsupportedWcagVersionException` (`audit.unsupported_wcag_version`) |
| **PM-3** | `AuditScope` | Initializing an `AuditScope` with a null, empty, or whitespace DOM string is prohibited; `ProjectId` must be a non-empty GUID. | `stateDiagram-ProjectAudit.md`, `AuditScope.cs` → `EmptyDomException` (`audit.empty_dom`), `InvalidProjectIdException` (`audit.invalid_project_id`) |
| **PM-4** | `Project` | `CompleteAudit()` and `FailAudit()` are forbidden until DOM extraction has occurred (`DomExtracted`); `ExtractDom()` is forbidden once a terminal state (`AuditCompleted` or `AuditFailed`) is reached. | `stateDiagram-ProjectAudit.md` → `InvalidProjectAuditTransitionException` (`project.invalid_audit_transition`) |
| **PM-5** | `Project` (Application) | Every project-scoped command or dashboard query requires the target `Project` to exist in the `projectmanagement` persistence store. | `stateDiagram-ProjectAudit.md` → `ProjectNotFoundException` (`project.not_found`) |
| **PM-6** | `Project` / `AuditScope` | Internal collections (`Scopes`, `ScreenshotReferences`, `DomainEvents`) are defensively copied and exposed strictly as `IReadOnlyCollection<T>` so callers cannot bypass aggregate invariants. | `Project.cs`, `AuditScope.cs`, `RichModelTests.cs` |

> **Cross-context invariant note:** `Subscription` activation (`CardDeclinedException`) is owned exclusively by `AccountAndBilling`, and `AuditScore` range (`0–100`, `InvalidAuditScoreException`) is owned exclusively by `AuditAndCompliance`. `ProjectManagement` never mutates foreign aggregates or database schemas.

---

## Stage 2 — Context Map

### 2.1 Context Map Diagram

Arrows indicate the influence direction from **Upstream `[U]`** to **Downstream `[D]`** (who owns/dictates the published model or contract), not necessarily HTTP request initiation direction.

```mermaid
flowchart LR
    subgraph AccessAudit["AccessAudit Microservices System"]
        PM["ProjectManagement\n(Core)"]
        AC["AuditAndCompliance\n(Core)"]
        AB["AccountAndBilling\n(Generic)"]
    end

    SCRAPER["External Headless Browser /\nDOM Scraper"]
    PG["External Payment Gateway\n(Stripe / Legacy PSP)"]
    IDP["External Identity Provider\n(OIDC / Entra ID)"]
    LLM["External AI / LLM Provider\n(Remediation Engine)"]

    SCRAPER -->|"[U] → [D] Customer–Supplier\nDOM HTML & screenshot paths"| PM
    PM -->|"[U] → [D] Customer–Supplier\nAuditScope capture & WcagVersion"| AC
    AC -->|"[U] → [D] Open Host Service + Published Language\nOpenAPI 3.1 (/api/v1/compliance-*) & ComplianceReportGenerated"| PM
    AB -->|"[U] → [D] Open Host Service + Published Language\nSubscription entitlement API & SubscriptionActivated"| PM
    PG -->|"[U] → [D] Anti-Corruption Layer\nLegacy PSP DTOs → Subscription & MoneyAmount"| AB
    IDP -->|"[U] → [D] Conformist\nStandard OIDC JWT claims (sub, email, roles)"| AB
    LLM -->|"[U] → [D] Anti-Corruption Layer\nProvider JSON responses → WCAG remediation advice"| AC
```

*(Note: `AccountAndBilling` and `AuditAndCompliance` follow the **Separate Ways** pattern—they maintain zero direct code, HTTP, event, or database dependencies between each other.)*

### 2.2 Relationship Rationale Table

| Upstream → Downstream | Relationship Pattern | Who dictates the model? | Why this pattern? | Main risk |
|---|---|---|---|---|
| **External Headless Browser / DOM Scraper → ProjectManagement** | **Customer–Supplier** | Scraper supplies raw DOM/screenshot payloads; `ProjectManagement` negotiates capture metadata format. | `ProjectManagement` imports captured DOM snapshots and screenshot references without embedding browser automation inside the domain. | Changes to crawler output formatting or huge DOM payloads could trigger `EmptyDomException` or ingestion failures. |
| **ProjectManagement → AuditAndCompliance** | **Customer–Supplier** | `ProjectManagement` owns `Project` / `AuditScope` capture events and snapshots; `AuditAndCompliance` negotiates required DOM and `WcagVersion` fields. | `AuditAndCompliance` requires validated `WebsiteUrl`, `WcagVersion`, and captured DOM text to run `IWcagScoringPolicy`, without accessing `projectmanagement` tables. | Breaking changes in `AuditScope` capture fields could delay WCAG evaluation pipelines. |
| **AuditAndCompliance → ProjectManagement** | **Open Host Service + Published Language** | `AuditAndCompliance` owns and publishes the versioned OpenAPI 3.1 contract (`docs/contracts/openapi-audit-and-compliance.yaml`) and `ComplianceReportGenerated` event. | `ProjectManagement` invokes compliance evaluations and reads `ComplianceReport` / `AuditScore` results for `InteractiveIssueDashboardDto` via a stable, versioned JSON contract rather than sharing domain assemblies. | Schema drift between OpenAPI specification and server implementation could break dashboard rendering if contract tests (`FF-06`) are skipped. |
| **AccountAndBilling → ProjectManagement** | **Open Host Service + Published Language** | `AccountAndBilling` owns subscription status and entitlement contracts. | `ProjectManagement` checks whether a user's `Subscription` is active before running paid audits, without seeing payment gateways, invoices, or card statuses. | Stale cached entitlement status or delayed `SubscriptionActivated` events may briefly block newly subscribed users. |
| **External Payment Gateway → AccountAndBilling** | **Anti-Corruption Layer** | External Payment Gateway dictates its wire protocol, cent-based amounts, and numeric decline codes; `AccountAndBilling` owns `Subscription`, `MoneyAmount`, and `CardDeclinedException`. | Directly resolves the Event Storming Hot Spot in `Subscription.cs` ("Who is responsible for storing personal and payment sensitive data?"): prevents raw card numbers, integer-cent encodings, and foreign error codes from polluting the billing domain. | Maintenance cost of translation code and subtle currency/rounding or error-code mapping defects when the gateway updates its API. |
| **External Identity Provider (OIDC) → AccountAndBilling** | **Conformist** | External OIDC provider dictates standard JWT claims (`sub`, `email`, `roles`). | Authentication is a generic capability; conforming to standard OIDC tokens eliminates custom credential storage and security risk. | Vendor lock-in to provider-specific custom claims if not restricted to standard OIDC claims. |
| **External AI / LLM Provider → AuditAndCompliance** | **Anti-Corruption Layer** | AI/LLM vendor dictates prompt/completion JSON schemas and rate-limit error formats; `AuditAndCompliance` owns WCAG finding and remediation models. | Shields WCAG domain logic from volatile LLM API versions, token limits, and model-specific JSON wrappers, allowing provider swaps without touching domain code. | Translation overhead and non-deterministic external responses requiring strict output validation. |
| **AccountAndBilling ↔ AuditAndCompliance** | **Separate Ways** | Each context independently owns its model; no shared contract exists. | Billing/subscriptions and WCAG scoring/AI analysis have no business reason to couple directly; any plan-quota gating happens at audit workflow initiation in `ProjectManagement`. | If future usage-based billing per AI token is introduced, a dedicated metering event contract will need to be designed explicitly. |

### 2.3 Shared Kernel Decision

AccessAudit intentionally defines **no binary Shared Kernel** between microservices:

- No entities, aggregates, repositories, EF Core DbContexts, DTOs, or compiled `*.Domain` assemblies are shared across `ProjectManagement`, `AuditAndCompliance`, and `AccountAndBilling`.
- Small conceptual Value Objects needed in more than one context (such as `WcagVersion` in `ProjectManagement` and `AuditAndCompliance`) are implemented locally inside each service's own `*.Domain` project and exchanged over HTTP/events as primitive Published Language values (e.g., `"2.0"`, `"2.1"`, `"2.2"`).
- This guarantees independent deployments, prevents release lockstep, and directly satisfies microservice autonomy rule `FF-05` in `docs/architecture/fitness-functions.md`.

### 2.4 Integration Contracts and Database Boundaries

- **Synchronous Published Language contract**: `docs/contracts/openapi-audit-and-compliance.yaml` (`/api/v1/compliance-evaluations`, `/api/v1/compliance-reports/{complianceReportId}`, `/api/v1/compliance-reports/{complianceReportId}/re-evaluations`).
- **Asynchronous integration events**: Versioned JSON payloads (`schemaVersion: 1`, `eventId`, `occurredAtUtc`) with consumer-side deduplication by `eventId`.
- **Schema-per-service ownership**:
  - `ProjectManagement` → SQL schema `projectmanagement` (enforced in `ProjectManagementDbContext.cs`)
  - `AuditAndCompliance` → SQL schema `auditandcompliance`
  - `AccountAndBilling` → SQL schema `accountandbilling`
- Zero cross-schema `FOREIGN KEY` constraints, zero cross-schema `JOIN`s, and zero direct reads/writes to another service's tables.

---

## Stage 3 — Anti-Corruption Layer Specification

### 3.1 Selected Boundary

**`External Payment Gateway [U] → AccountAndBilling [D]`**

As documented in the Event Storming Hot Spot inside `AccessAudit.AccountAndBilling.Domain/Aggregates/Subscription.cs`:

> *"Who is responsible for storing personal and payment sensitive data? Ten agregat domenowy celowo nie przyjmuje numeru karty kredytowej. Polega wyłącznie na statusie zwróconym przez zewnętrzny Payment System."*

The external payment gateway speaks a foreign wire contract (`GatewayChargeRequestDto`, `GatewayChargeResponseDto`, `GatewayErrorDto`) with integer minor-unit amounts (`TX_AMT_CENTS`), uppercase gateway status strings (`CAPTURED`, `DECLINED`), Unix epoch timestamps, and numeric ISO-8583-style error codes (`05`, `51`, `91`). The ACL isolates `AccessAudit.AccountAndBilling.Domain` (`Subscription`, `SubscriptionId`, `MoneyAmount`, `CardDeclinedException`) from all gateway concepts and PCI-sensitive payloads.

### 3.2 ACL Flow Diagram

```mermaid
sequenceDiagram
    participant App as AccountAndBilling Application
    participant Port as IPaymentGatewayPort
    participant Acl as PaymentGatewayAcl
    participant Trans as PaymentGatewayTranslator
    participant Adapter as HttpPaymentGatewayAdapter
    participant Ext as External Payment Gateway

    App->>Port: AuthorizeSubscriptionChargeAsync(subscriptionId, amount, token, idempotencyKey, ct)
    Port->>Acl: Dispatch to ACL implementation
    Acl->>Trans: ToGatewayRequest(subscriptionId, amount, token, idempotencyKey)
    Trans-->>Acl: GatewayChargeRequestDto (TX_AMT_CENTS, TX_CURR, CARD_TOK_REF)
    Acl->>Adapter: SendChargeAsync(requestDto, ct)
    Adapter->>Ext: POST /gateway/v2/charges

    alt Charge captured (PG_STATUS = "CAPTURED", PG_ERR_CODE = "00")
        Ext-->>Adapter: HTTP 200 GatewayChargeResponseDto
        Adapter-->>Acl: GatewayChargeResponseDto
        Acl->>Trans: ToDomainResult(responseDto)
        Trans-->>Acl: PaymentAuthorizationResult (IsAuthorized = true, TransactionRef)
        Acl-->>Port: PaymentAuthorizationResult
        Port-->>App: Subscription.ProcessPayment(paymentGatewaySuccess: true)
    else Card declined (PG_ERR_CODE = "05" or "51")
        Ext-->>Adapter: HTTP 402 GatewayErrorDto
        Adapter-->>Acl: GatewayErrorDto
        Acl->>Trans: ToDomainException(errorDto, subscriptionId)
        Trans-->>Acl: CardDeclinedException (billing.card_declined)
        Acl-->>Port: Throws CardDeclinedException
        Port-->>App: Subscription remains inactive (IsActive = false); no auto-retry
    else Gateway timeout or HTTP 503 (PG_ERR_CODE = "91")
        Ext-->>Adapter: Timeout / HTTP 503
        Adapter-->>Acl: PaymentGatewayUnavailableException
        Acl-->>Port: Throws PaymentGatewayUnavailableException
        Port-->>App: Reconcile status via GetChargeStatusAsync before any retry
    end
```

### 3.3 Domain-Facing Port (C# Signature Sketch)

Location: `AccessAudit.AccountAndBilling.Application.Ports`  
*(Design specification for ANC Lab 5–6 implementation; uses exclusively domain types—zero foreign DTOs or HTTP client types.)*

```csharp
using AccessAudit.AccountAndBilling.Domain.ValueObjects;

namespace AccessAudit.AccountAndBilling.Application.Ports;

public interface IPaymentGatewayPort
{
    Task<PaymentAuthorizationResult> AuthorizeSubscriptionChargeAsync(
        SubscriptionId subscriptionId,
        MoneyAmount amount,
        PaymentToken paymentToken,
        Guid idempotencyKey,
        CancellationToken cancellationToken = default);

    Task<PaymentAuthorizationResult> GetChargeStatusAsync(
        SubscriptionId subscriptionId,
        Guid idempotencyKey,
        CancellationToken cancellationToken = default);

    Task<PaymentRefundResult> RefundChargeAsync(
        GatewayTransactionId transactionId,
        MoneyAmount amount,
        string reason,
        Guid idempotencyKey,
        CancellationToken cancellationToken = default);
}
```

#### Component Responsibilities

| Component | Namespace & Visibility | Responsibility |
|---|---|---|
| `IPaymentGatewayPort` | `AccessAudit.AccountAndBilling.Application.Ports` (`public`) | Domain-facing contract for charging, reconciling, and refunding subscription payments using only domain types (`SubscriptionId`, `MoneyAmount`). |
| `PaymentGatewayAcl` | `AccessAudit.AccountAndBilling.Infrastructure.Acl` (`internal sealed`) | Implements `IPaymentGatewayPort`; coordinates translation, adapter invocation, and mapping of foreign failures into domain exceptions. |
| `PaymentGatewayTranslator` | `AccessAudit.AccountAndBilling.Infrastructure.Acl` (`internal sealed`) | Pure, stateless translation between `MoneyAmount`/`SubscriptionId` and `GatewayChargeRequestDto`/`GatewayChargeResponseDto`/`GatewayErrorDto`. No network I/O. |
| `HttpPaymentGatewayAdapter` | `AccessAudit.AccountAndBilling.Infrastructure.Acl` (`internal sealed`) | Owns `HttpClient`, TLS/API-key headers, timeouts, cancellation tokens, and raw JSON deserialization of foreign gateway DTOs. |
| `GatewayChargeRequestDto`, `GatewayChargeResponseDto`, `GatewayErrorDto` | `AccessAudit.AccountAndBilling.Infrastructure.Acl` (`internal sealed`) | Foreign wire-contract DTOs strictly quarantined inside Infrastructure; forbidden in `Domain` and `Application` (`FF-04`). |

### 3.4 Foreign-to-Domain Mapping Table

| Foreign Field / Error Code | Illustrative Foreign Value | AccessAudit Domain Equivalent | Translation & Validation Rule |
|---|---|---|---|
| `TX_AMT_CENTS` + `TX_CURR` | `19900` + `"pln"` | **`MoneyAmount`** *(Lab 2 VO)* | Convert integer minor units to decimal (`199.00m`) using invariant culture and normalize currency to 3-letter uppercase ISO (`"PLN"`). Reject negative amounts or non-3-character currencies via `InvalidCurrencyException` before invoking the gateway; reject unsupported currencies explicitly. |
| `SUB_EXT_REF` | `"sub_7c9e6679-7425-40de-944b-e07fc1f90ae7"` | **`SubscriptionId`** *(Lab 2 ID)* | Strip/prepend `"sub_"` prefix and parse strict UUID into `SubscriptionId`; fail fast on malformed references. |
| `CARD_TOK_REF` | `"tok_visa_accessaudit_4242"` | `PaymentToken` | Forward opaque tokenized reference only; reject raw PAN patterns (13–19 digits) at the boundary so sensitive card data never enters the domain. |
| `TX_ID` | `"pg_tx_20261206_00891"` | `GatewayTransactionId` | Wrap non-empty external transaction ID into an immutable internal value object; fail if `"CAPTURED"` arrives with an empty `TX_ID`. |
| `TX_PROCESSED_EPOCH` | `1796591783` | `DateTimeOffset` (UTC) | Convert Unix epoch seconds to `DateTimeOffset.FromUnixTimeSeconds(...)` in UTC; never rely on server local time. |
| `PG_ERR_CODE = "05"` / `"51"` (`CARD_DECLINED` / `INSUFFICIENT_FUNDS`) | `"05"` | **`CardDeclinedException`** *(Lab 2 Exception, `billing.card_declined`)* | Translate to domain `CardDeclinedException(subscriptionId)` so `Subscription.IsActive` remains `false` without leaking ISO-8583 codes into Application or Domain. |
| `PG_ERR_CODE = "91"` / HTTP `503` / Timeout | `"91"` | `PaymentGatewayUnavailableException` | Treat charge outcome as unknown; log foreign diagnostics in Infrastructure only and require status reconciliation via `GetChargeStatusAsync` before any retry. |

### 3.5 Failure Handling, Verification Scenarios, and Trade-Offs

- **Failure handling**: `Subscription.ProcessPayment(true)` is called **only** when `IPaymentGatewayPort` returns an explicit authorized result with a non-empty `GatewayTransactionId`. A declined card throws `CardDeclinedException` and is never auto-retried. A transport timeout leaves the outcome uncertain, so the application reconciles via `GetChargeStatusAsync` using the same `idempotencyKey` before attempting a new charge.
- **Planned ACL verification scenarios**:
  1. `MoneyAmount(199.00m, "PLN")` under `pl-PL` culture translates to `TX_AMT_CENTS = 19900`, `TX_CURR = "PLN"` (never locale-dependent decimal comma strings).
  2. Foreign `PG_ERR_CODE = "05"` translates to `CardDeclinedException` (`billing.card_declined`) and keeps `Subscription.IsActive == false`.
  3. `"CAPTURED"` response with blank `TX_ID` fails translation and does not activate `Subscription`.
  4. Architecture guard `FF-04` verifies zero references from `AccessAudit.AccountAndBilling.Domain` and `.Application` to `AccessAudit.AccountAndBilling.Infrastructure.Acl` or `Gateway*Dto`.
- **Trade-off**: Maintaining `PaymentGatewayTranslator` and separate `Gateway*Dto` records adds boilerplate and mapping unit tests, but completely decouples AccessAudit's billing domain from gateway API churn and PCI scope—allowing Stripe, Adyen, or Przelewy24 to be swapped behind `IPaymentGatewayPort` without modifying `Subscription` or `MoneyAmount`.

---

## Definition of Done — Lab 3 Task 1

| Acceptance Criterion | Status | Evidence in Repository |
|---|---|---|
| All contexts (≥ 3) classified with business justifications and microarchitecture | Complete | Section 1.1: `ProjectManagement` (Core), `AuditAndCompliance` (Core), `AccountAndBilling` (Generic). |
| Bounded Context Canvas for one Core context with ≥ 5 Ubiquitous Language terms and Lab 2 invariants | Complete | Section 1.2: `ProjectManagement` canvas, 9 glossary terms, rules `PM-1`–`PM-6` traced to `aggregates-and-invariants.md` & `stateDiagram-ProjectAudit.md`. |
| Context Map Mermaid `flowchart` with ≥ 1 external system, `[U]` / `[D]` labels, ≥ 4 distinct patterns, and rationale table | Complete | Sections 2.1–2.2: 3 services, 4 external systems, 7 `[U] → [D]` edges + Separate Ways (5 distinct patterns: Customer–Supplier, OHS + Published Language, ACL, Conformist, Separate Ways), full rationale table. |
| ACL specification with flow diagram (including error path), C# port signature (1–5 methods), and ≥ 3 foreign mappings including a Lab 2 VO | Complete | Sections 3.1–3.4: `IPaymentGatewayPort` (3 methods), `sequenceDiagram` with decline & timeout paths, 7 mappings including Lab 2 `MoneyAmount`, `SubscriptionId`, and `CardDeclinedException`. |
| Stored in repository at `docs/architecture/context-map.md` | Complete | This file (`docs/architecture/context-map.md`). |
