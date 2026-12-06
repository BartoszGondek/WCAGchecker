# AccessAudit — Lab 6: Resilience Policies, 5-Layer Pipeline & Circuit Breaker Design

## Scope and Traceability

This document specifies the synchronous network resilience architecture (**Lab 6**) for the **WCAG AccessAudit System**, grounded directly in the team's Lab 3–Lab 5 artifacts:

- Lab 3 Bounded Contexts, Context Map & Payment Gateway ACL: `docs/architecture/context-map.md`
- Lab 4 Architectural Fitness Functions (`FF-05`, `FF-06`, `FF-07`): `docs/architecture/fitness-functions.md`
- Lab 4/5 Contract-First OpenAPI 3.1 Specification: `docs/contracts/openapi-audit-and-compliance.yaml` (`v1.1.0`)
- Lab 5 REST Catalog, `Idempotency-Key` Architecture & RFC 9457 `IsRetriable` Error Matrix: `docs/architecture/rest-and-error-catalog.md`

### Primary Synchronous Network Call Protected

| Attribute | AccessAudit Value |
|---|---|
| **Calling Service (Downstream `[D]`)** | `ProjectManagement` (`AccessAudit.ProjectManagement.Application` → `ExtractDomAndCaptureScreenshotsCommandHandler`) |
| **Outgoing Port** | `IComplianceEvaluationPort` (`AccessAudit.ProjectManagement.Application.Ports`) |
| **HTTP Adapter (Polly v8 Pipeline Owner)** | `HttpComplianceClient` (`AccessAudit.ProjectManagement.Infrastructure.Clients`) |
| **Target Service (Upstream `[U]`)** | `AuditAndCompliance` (`AccessAudit.AuditAndCompliance.Presentation`) |
| **Endpoint** | `POST /api/v1/compliance-evaluations` (`operationId: evaluateAuditScope`) |
| **Idempotency Protection** | Fixed UUID `Idempotency-Key` generated once in `ExtractDomAndCaptureScreenshotsCommandHandler` **before** invoking `IComplianceEvaluationPort` (never inside `Retry`) |
| **Domain Fallback Strategy** | **Controlled Fail Fast (`HTTP 503` + `Retry-After: 15`)** keeping `Project` in `DomExtracted` state (never fabricating a fake `AuditCompleted` or synthetic `AuditScore`); optional background **Store & Forward (`202 Accepted`)** outbox worker for non-blocking dashboard refresh |

---

## Stage 1 — Diagram 1: 5-Layer Resilience Pipeline (`flowchart LR`)

### Timeout Budget Verification

To guarantee that `TotalRequestTimeout` never kills a legitimate retry cycle prematurely while still enforcing a hard upper SLA cap for `ProjectManagement`, the configured numbers satisfy:

$$\text{TotalRequestTimeout} > (N_{\text{retries}} + 1) \times \text{AttemptTimeout} + \sum_{k=1}^{N_{\text{retries}}} t_{\text{backoff}}(k)$$

- `MaxRetryAttempts` ($N_{\text{retries}}$) = **`3`** $\rightarrow$ `4` total attempts $\times$ `AttemptTimeout` (`2.0 s`) = **`8.0 s`**
- `Exponential Backoff + Jitter` (`BaseDelay = 1.0 s`, `UseJitter = true`) $\rightarrow$ nominal backoff budget `1.0 s + 2.0 s + 4.0 s` = **`7.0 s`**
- Combined worst-case retry execution + nominal backoff = `8.0 s + 7.0 s` = **`15.0 s`**
- **`TotalRequestTimeout` = `16.0 s`** $\rightarrow$ **`16.0 s > 15.0 s`** (valid with `1.0 s` orchestration headroom).

### 5-Layer Pipeline Diagram (Outside $\rightarrow$ Inside)

```mermaid
flowchart LR
    Caller["ExtractDomAndCaptureScreenshotsCommandHandler<br/>(AccessAudit.ProjectManagement.Application)<br/>Creates fixed Idempotency-Key = K1<br/>BEFORE calling the port"]

    subgraph Pipeline["Resilience Pipeline: HttpComplianceClient (implements IComplianceEvaluationPort)"]
        L1["1. Fallback<br/>Catches BrokenCircuitException /<br/>TimeoutRejectedException /<br/>RateLimiterRejectedException<br/>Keeps Project in DomExtracted<br/>Returns HTTP 503 + Retry-After: 15<br/>(compliance.service_unavailable)"]

        L2["2. TotalRequestTimeout<br/>Total SLA budget: 16.0 s<br/>(16.0 s > 4 x 2.0 s + 7.0 s = 15.0 s)"]

        L3["3. Retry (Backoff + Jitter)<br/>MaxRetryAttempts = 3<br/>Exponential: BaseDelay = 1.0 s,<br/>UseJitter = true (1s + 2s + 4s)<br/>ShouldHandle: 502, 503, 504, 408, 429,<br/>Timeout, 409 (idempotency.request_in_progress<br/>after Retry-After)<br/>NO RETRY (Lab 5): 400, 404, 422<br/>(validation.contract_violation,<br/>project.invalid_website_url,<br/>compliance.scope_not_found,<br/>audit.unsupported_wcag_version,<br/>audit.empty_dom,<br/>idempotency.payload_mismatch)"]

        L4["4. Circuit Breaker + Bulkhead<br/>Circuit Breaker (same ShouldHandle):<br/>FailureRatio >= 50% in 30 s,<br/>MinimumThroughput = 10,<br/>BreakDuration = 15 s<br/>(400/404/422 NEVER trip CB)<br/>Bulkhead (Concurrency Limiter):<br/>50 parallel / 25 queued"]

        L5["5. AttemptTimeout<br/>Per-attempt limit: 2.0 s<br/>Cancels per-try<br/>CancellationToken"]

        L1 --> L2 --> L3 --> L4 --> L5
    end

    Target["AuditAndCompliance.Presentation<br/>POST /api/v1/compliance-evaluations<br/>Header: Idempotency-Key: K1<br/>Header: traceparent: 00-..."]

    Caller --> L1
    L5 --> Target
```

### Layer-by-Layer Parameter Specification

| Layer (Outer $\rightarrow$ Inner) | Component | Concrete Parameters | Alignment with Lab 4 (`FF-07`) & Lab 5 (`IsRetriable`) |
|---|---|---|---|
| **1 (Outermost)** | **Fallback** | Catches `BrokenCircuitException`, `TimeoutRejectedException`, `RateLimiterRejectedException`, `ComplianceServiceUnavailableException`; throws `ComplianceServiceUnavailableException(retryAfterSeconds: 15)` $\rightarrow$ RFC 9457 `HTTP 503` + `Retry-After: 15` (`compliance.service_unavailable`). | Never marks `Project` as `AuditCompleted` and never invents a synthetic `AuditScore` (`FF-02` & tolerant-reader rule in `FF-06`). Preserves shared W3C `traceId`. |
| **2** | **TotalRequestTimeout** | `16.0 s` overall cap across all retries and delays. | Strictly greater than `(3 + 1) × 2.0 s + (1.0 s + 2.0 s + 4.0 s) = 15.0 s`; prevents runaway request latency on client HTTP connections. |
| **3** | **Retry + Exponential Backoff + Jitter** | `MaxRetryAttempts = 3`, `BackoffType = Exponential`, `Delay = 1.0 s`, `UseJitter = true`. `ShouldHandle`: `502`, `503` (`compliance.service_unavailable`), `504` (`compliance.upstream_timeout`), `408`, `429`, `TimeoutRejectedException`, `HttpRequestException`, and conditional `409` (`idempotency.request_in_progress`) honoring `Retry-After`. | Jitter eliminates synchronized **Retry Storms (Self-DDoS)**. Excludes all Lab 5 `IsRetriable = No` errors (`400`, `404`, `422`). Re-uses the exact same `Idempotency-Key` on every attempt so `auditandcompliance.IdempotentRequests` guarantees zero duplicate evaluations (`FF-07`). |
| **4** | **Circuit Breaker + Bulkhead** | **CB:** `FailureRatio = 0.50`, `SamplingDuration = 30 s`, `MinimumThroughput = 10`, `BreakDuration = 15 s`, same `ShouldHandle` predicate.<br>**Bulkhead:** `PermitLimit = 50` concurrent executions, `QueueLimit = 25` queued requests. | `MinimumThroughput = 10` prevents a single night-time glitch from opening the circuit. Excluding `422`/`400`/`404` guarantees business validation errors (e.g., `audit.unsupported_wcag_version`, `audit.empty_dom`) never close the system. Bulkhead isolates `ProjectManagement` worker threads from a slow/zombie `AuditAndCompliance` instance. |
| **5 (Innermost)** | **AttemptTimeout** | `2.0 s` per single outbound HTTP attempt via linked `CancellationToken`. | Placed **inside** `Retry` and `Circuit Breaker` so each single slow attempt fails fast, counts toward `FailureRatio`, and can be retried cleanly within the `16.0 s` total budget. |

---

## Stage 1 — Diagram 2: Outage Flow, Circuit Breaker (`Closed → Open → Half-Open`), `0 ms` Rejection & Fallback

```mermaid
sequenceDiagram
    autonumber
    participant Client as Client / Dashboard UI
    participant PM as ProjectManagement<br/>(ExtractDomCommandHandler<br/>+ Fallback Layer 1)
    participant Retry as Layer 3: Retry<br/>(Backoff + Jitter)
    participant CB as Layer 4: Circuit Breaker<br/>(50% / 30s, MinThru=10, Break=15s)
    participant AC as AuditAndCompliance.Presentation<br/>(POST /api/v1/compliance-evaluations)

    Note over PM,AC: Phase 1 — Outage begins: AuditAndCompliance returns 503 / hits 2.0 s AttemptTimeout

    Client->>PM: POST /api/v1/projects/{id}/dom-captures (Idempotency-Key: K1)
    PM->>PM: ExtractDom() -> state = DomExtracted<br/>Fixes Idempotency-Key = K1 before port call
    PM->>Retry: EvaluateAuditScopeAsync(scope, Idempotency-Key: K1)
    Retry->>CB: Attempt 1 (CB State: Closed)
    CB->>AC: POST /api/v1/compliance-evaluations (Idempotency-Key: K1)
    AC-->>CB: HTTP 503 / AttemptTimeout (2.0 s)
    Note over Retry,CB: Transient failure matches ShouldHandle.<br/>Backoff ~1.0 s + Jitter (same Idempotency-Key: K1)
    Retry->>CB: Attempt 2 (same Idempotency-Key: K1)
    CB->>AC: POST /api/v1/compliance-evaluations (Idempotency-Key: K1)
    AC-->>CB: HTTP 503 (compliance.service_unavailable)
    Note over CB: FailureRatio >= 50% with >= 10 requests in 30 s!<br/>Circuit Breaker transitions: Closed -> Open (BreakDuration = 15 s)
    CB-->>Retry: BrokenCircuitException (stops remaining retries immediately)
    Retry-->>PM: BrokenCircuitException
    Note over PM: Layer 1 Fallback executes:<br/>Project stays DomExtracted (no fake AuditCompleted)
    PM-->>Client: HTTP 503 application/problem+json + Retry-After: 15<br/>errorCode: compliance.service_unavailable

    Note over PM,AC: Phase 2 — Circuit is Open: Fail Fast in 0 ms (no network call, no Retry Storm)

    Client->>PM: POST /api/v1/projects/{id2}/dom-captures (Idempotency-Key: K2)
    PM->>Retry: EvaluateAuditScopeAsync(scope2, Idempotency-Key: K2)
    Retry->>CB: Attempt 1 (CB State: Open)
    CB-->>Retry: Rejects in 0 ms with BrokenCircuitException
    Retry-->>PM: BrokenCircuitException
    PM-->>Client: HTTP 503 application/problem+json + Retry-After: 15<br/>(Project stays DomExtracted; threads protected)

    Note over CB,AC: BreakDuration (15 s) elapses -> Circuit Breaker transitions: Open -> Half-Open

    Client->>PM: POST /api/v1/projects/{id3}/dom-captures (Idempotency-Key: K3)
    PM->>Retry: EvaluateAuditScopeAsync(scope3, Idempotency-Key: K3)
    Retry->>CB: Single Probe Call (CB State: Half-Open)
    CB->>AC: POST /api/v1/compliance-evaluations (Idempotency-Key: K3)

    alt AuditAndCompliance recovered (probe succeeds)
        AC-->>CB: HTTP 201 Created + Location + ComplianceEvaluationResult
        Note over CB: Probe succeeded -> Circuit Breaker transitions: Half-Open -> Closed
        CB-->>Retry: 201 Created
        Retry-->>PM: ComplianceEvaluationResult (AuditScore = 92)
        PM-->>Client: HTTP 201 Created (normal flow restored)
    else AuditAndCompliance still failing (probe fails)
        AC-->>CB: HTTP 503 / AttemptTimeout (2.0 s)
        Note over CB: Probe failed -> Circuit Breaker transitions: Half-Open -> Open (another 15 s)
        CB-->>Retry: BrokenCircuitException
        Retry-->>PM: BrokenCircuitException
        PM-->>Client: HTTP 503 application/problem+json + Retry-After: 15<br/>errorCode: compliance.service_unavailable
    end
```

---

## Secondary Boundary Policy: `AccountAndBilling` → External Payment Gateway (Lab 3 ACL)

For the financial boundary behind `IPaymentGatewayPort` (`HttpPaymentGatewayAdapter` inside `AccessAudit.AccountAndBilling.Infrastructure.Acl`), AccessAudit enforces stricter payment-safety rules:

1. **Same 5-layer outside-to-inside order**, with `AttemptTimeout = 2.5 s`, `MaxRetryAttempts = 2` (3 tries = `7.5 s`), Exponential Backoff + Jitter (`1.0 s + 2.0 s = 3.0 s`), and `TotalRequestTimeout = 12.0 s` (`12.0 s > 10.5 s`).
2. **Mandatory reconciliation before retry on uncertain timeout:** If `AuthorizeSubscriptionChargeAsync` times out (`504` / `TimeoutRejectedException`) or receives `PG_ERR_CODE = "91"`, `PaymentGatewayAcl` queries `GetChargeStatusAsync(subscriptionId, idempotencyKey)` before issuing a duplicate charge attempt (`FF-07`).
3. **Strict exclusion of business declines (`422`):** `CardDeclinedException` (`billing.card_declined`, `PG_ERR_CODE = "05"` / `"51"`), `CurrencyMismatchException` (`billing.currency_mismatch`), and `InvalidCurrencyException` (`billing.invalid_currency`) are **never** retried and **never** trip the Circuit Breaker.
4. **Domain-safe Fallback (NEVER fake authorization):** On `BrokenCircuitException` or `PaymentGatewayUnavailableException`, Fallback MUST return controlled **Fail Fast `HTTP 503` + `Retry-After: 15`** (`billing.payment_gateway_unavailable`) and keep `Subscription.IsActive == false` — returning a fake `Authorized = true` would cause direct financial loss.

---

## SRE Lessons from Chaos Simulator & Common Design Mistakes Prevented

### Mapping the 3 Chaos Simulator SRE Missions to AccessAudit

| Chaos Simulator Mission | Failure Mode | How It Is Prevented in AccessAudit |
|---|---|---|
| **Mission 1 — Zombie ERP kills catalog** | Slow upstream dependency exhausts caller thread pool, causing cascading failure across unrelated endpoints. | **Bulkhead** (`50` parallel / `25` queued) + short **`AttemptTimeout = 2.0 s`** + controlled **Fallback** (`503 + Retry-After: 15`, or async `202 Accepted` Store & Forward for background dashboard refresh) protect `ProjectManagement` CRUD endpoints even when `AuditAndCompliance` hangs. |
| **Mission 2 — Self-DDoS (Retry Storm) & double charge** | Wrong layer order (`AttemptTimeout` outside `Retry`), invalid `TotalRequestTimeout`, synchronized retries without Jitter, and `Guid.NewGuid()` inside the `Retry` loop. | Exact 5-layer order (`Fallback → TotalRequestTimeout → Retry+Jitter → CB+Bulkhead → AttemptTimeout`), valid timeout math (`16.0 s > 15.0 s`), **`UseJitter = true`**, and fixed `Idempotency-Key` generated in `Application` **before** calling `IComplianceEvaluationPort` / `IPaymentGatewayPort`. |
| **Mission 3 — Business `422` & 1 night-time error close the shop** | Catching all HTTP errors in `ShouldHandle` lets client `422` errors trip the Circuit Breaker; `MinimumThroughput = 1` trips on a single transient blip. | `ShouldHandle` explicitly excludes Lab 5 `400`/`404`/`422` business `errorCode` values (`audit.unsupported_wcag_version`, `audit.empty_dom`, `billing.card_declined`, `idempotency.payload_mismatch`), and Circuit Breaker enforces **`MinimumThroughput = 10`** in a `30 s` window with controlled `503` Fallback. |

### Troubleshooting Matrix (Design Invariants Checked)

| Anti-Pattern / Mistake | Why It Fails | Verified AccessAudit Setting |
|---|---|---|
| `TotalRequestTimeout < (N+1)*AttemptTimeout + Backoff` | Outer timeout aborts requests mid-retry before final attempt completes. | `16.0 s > (3 + 1) × 2.0 s + (1.0 s + 2.0 s + 4.0 s) = 15.0 s`. |
| Placing `AttemptTimeout` outside `Retry` | Single timeout kills all retries at once instead of bounding each attempt. | `TotalRequestTimeout` at Layer 2; `AttemptTimeout` at Layer 5 (innermost). |
| `ShouldHandle` handles "all exceptions / all non-2xx" | Business `422` errors trigger useless retries and falsely open the Circuit Breaker. | Whitelist transient codes (`502`, `503`, `504`, `408`, `429`, timeouts, `409` race) and explicitly exclude `400`, `401`, `403`, `404`, `422`. |
| `MinimumThroughput = 1` | A single isolated night-time error trips the breaker for all users. | `MinimumThroughput = 10` over `SamplingDuration = 30 s` (`FailureRatio = 0.50`). |
| Fallback fakes success (`AuditCompleted` or `Authorized = true`) | Corrupts WCAG compliance reporting or causes uncollected subscription revenue. | Controlled Fail Fast `HTTP 503` + `Retry-After: 15`; `Project` stays `DomExtracted`, `Subscription.IsActive` stays `false`. |

---

## Definition of Done — Lab 6 Checklist

- [ ] **Part 1 (Interactive In-Class Chaos Simulator):** Complete all `3 / 3` missions in `chaos-simulator-en.html` in the browser and attach the `"Raport SRE / Markdown"` screenshot when uploading to MS Teams *(manual interactive browser step outside this repository)*.
- [x] **Correct 5-layer order and timeout budget (Diagram 1):** `flowchart LR` in this file follows exact order `1. Fallback → 2. TotalRequestTimeout → 3. Retry + Jitter → 4. Circuit Breaker + Bulkhead → 5. AttemptTimeout`, satisfies `16.0 s > (3 + 1) × 2.0 s + (1 + 2 + 4) s = 15.0 s`, passes `Idempotency-Key` before `Retry`, and separates transient errors from Lab 5 business `errorCode` values.
- [x] **Circuit Breaker and Fallback flow (Diagram 2):** `sequenceDiagram` shows `Closed → Open → Half-Open`, `0 ms` fail-fast rejection (`BrokenCircuitException`), and domain-appropriate controlled `503` Fallback preserving `DomExtracted`.
- [x] **Repository location:** Saved at `docs/architecture/resilience-policies.md` and cross-linked with `docs/architecture/rest-and-error-catalog.md` and `docs/contracts/openapi-audit-and-compliance.yaml`.
