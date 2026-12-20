# AccessAudit — Lab 7: Event-Driven Architecture & Apache Kafka Topology

## Scope and Traceability

This document defines the asynchronous, event-driven integration architecture (**Lab 7**) for the **WCAG AccessAudit System** across all three microservices (`ProjectManagement`, `AuditAndCompliance`, and `AccountAndBilling`), prepared as a machine-readable specification for code generation in subsequent implementation labs:

- Lab 2 Value Objects & Strongly Typed IDs: `docs/architecture/aggregates-and-invariants.md`
- Lab 2 Aggregate Lifecycle & Scoring Strategy: `docs/architecture/stateDiagram-ProjectAudit.md`
- Lab 3 Bounded Contexts, Context Map & Payment Gateway ACL: `docs/architecture/context-map.md`
- Lab 4 Architectural Fitness Functions (`FF-01`..`FF-07`): `docs/architecture/fitness-functions.md`
- Lab 5 REST Catalog, `Idempotency-Key` & RFC 9457 Error Catalog: `docs/architecture/rest-and-error-catalog.md`
- Lab 6 Synchronous Resilience Policies: `docs/architecture/resilience-policies.md`
- Local KRaft Broker Infrastructure: `docker-compose.yml` (`accessaudit-kafka`, `apache/kafka:3.9.0`, `INTERNAL://kafka:29092`, `PLAINTEXT_HOST://localhost:9092`, `accessaudit-kafka-ui` on `http://localhost:8085`)

### End-to-End Business Process Covered

**Asynchronous WCAG Audit Execution & Entitlement-Gated Compliance Workflow** connecting all three AccessAudit microservices without violating **Separate Ways** (`AccountAndBilling` ↔ `AuditAndCompliance` maintain zero direct code, HTTP, event, or database dependencies):

1. **`AccountAndBilling` → `ProjectManagement`**: Publishes subscription entitlement state snapshots (`SubscriptionActivated` / `SubscriptionSuspended` + Tombstones) to `accountandbilling.subscription-snapshots.v1` (`cleanup.policy = compact`, `Key = SubscriptionId`) so `ProjectManagement` checks local subscription status with zero synchronous coupling to billing.
2. **`ProjectManagement` → `AuditAndCompliance`**: After persisting a captured DOM snapshot (`Project.AddAuditScope()` + `Project.ExtractDom()`), `ProjectManagement` publishes `AuditScopeCaptured` to `projectmanagement.audit-events.v1` (`Key = ProjectId`) and returns immediately to the caller without waiting for WCAG scoring or slow external LLM remediation.
3. **`AuditAndCompliance` → `ProjectManagement`**: Evaluates the DOM via `IWcagScoringPolicy` (`Wcag20ScoringPolicy` / `Wcag21ScoringPolicy` / `Wcag22ScoringPolicy`), saves `ComplianceReport` in `auditandcompliance.ComplianceReports`, and publishes either `ComplianceReportGenerated` (happy path) or `ComplianceEvaluationFailed` (business rejection, never `.dlq`) to `auditandcompliance.compliance-events.v1` (`Key = ProjectId`). `ProjectManagement` consumes the result and transitions `Project` via `CompleteAudit()` (`AuditCompleted`) or `FailAudit()` (`AuditFailed`).

---

## Part 1 — Process Workflow Diagram (Mermaid)

The diagram below traces the full asynchronous flow from the client HTTP request through each service's SQL Server database and Apache Kafka topics, covering:
- **Prerequisite entitlement sync** (`AccountAndBilling` → `ProjectManagement` via compacted snapshot topic),
- **Happy Path** (`AuditScopeCaptured` → `ComplianceReportGenerated` → `Project.CompleteAudit()`),
- **Business Rejection Path** (domain rule failure in `AuditAndCompliance` → `ComplianceEvaluationFailed` → `Project.FailAudit()`, **never** routed to `.dlq`),
- **Poison Pill Error Path** (malformed JSON / missing required fields → **0 retries** → `<topic>.dlq` with `acks = all` and diagnostic headers → manual `Commit()` to unblock the partition).

```mermaid
sequenceDiagram
    autonumber
    participant Client as Client / DOM Scraper
    participant AB as AccountAndBilling<br/>(SQL: accountandbilling)
    participant PM as ProjectManagement<br/>(SQL: projectmanagement)<br/>group.id: accessaudit-projectmanagement-cg
    participant Kafka as Apache Kafka (KRaft)<br/>kafka:29092 (Docker) / localhost:9092 (Host)
    participant AC as AuditAndCompliance<br/>(SQL: auditandcompliance)<br/>group.id: accessaudit-auditandcompliance-cg
    participant DLQ as Dead Letter Topics (.dlq)<br/>Retention: 30 days + SRE Alert

    Note over AB,PM: Prerequisite — Subscription Entitlement Sync (Separate Ways preserved: AB never talks to AC)
    AB->>AB: Subscription.ProcessPayment(true)<br/>Save accountandbilling.Subscriptions
    AB->>Kafka: Produce SubscriptionActivated<br/>Topic: accountandbilling.subscription-snapshots.v1<br/>Key: SubscriptionId | cleanup.policy: compact | acks=all
    Kafka->>PM: Consume (group.id: accessaudit-projectmanagement-entitlements-cg)<br/>EnableAutoCommit = false
    PM->>PM: Upsert local entitlement projection (SaveChangesAsync)
    PM->>Kafka: Manual Commit(offset) AFTER SQL commit

    Note over Client,AC: Main Process — Asynchronous WCAG Audit Execution
    Client->>PM: POST /api/v1/projects/{projectId}/dom-captures<br/>(Prototype route: POST /api/projects/{projectId}/captures)<br/>Header: Idempotency-Key + correlation-id
    PM->>PM: Load tracked Project (verify active entitlement & WcagVersion)<br/>project.AddAuditScope(dom, screenshots)<br/>project.ExtractDom() (Registered -> DomExtracted)<br/>SaveChangesAsync() -> projectmanagement.Projects & AuditScopes
    PM->>Kafka: Produce AuditScopeCaptured (past tense)<br/>Topic: projectmanagement.audit-events.v1<br/>Key: ProjectId | acks=all | idempotence=true
    PM-->>Client: HTTP 201 Created / 202 Accepted<br/>(Immediate response — does not block on WCAG/AI scoring!)

    Kafka->>AC: Consume AuditScopeCaptured<br/>Topic: projectmanagement.audit-events.v1<br/>group.id: accessaudit-auditandcompliance-cg<br/>EnableAutoCommit = false (fresh CreateAsyncScope per message)

    alt Happy Path — Valid JSON & Valid WCAG Domain Rules
        AC->>AC: Deserialize AuditScopeCapturedEvent<br/>new ComplianceReport(...) + IWcagScoringPolicy (2.0 / 2.1 / 2.2)<br/>SaveChangesAsync() -> auditandcompliance.ComplianceReports
        AC->>Kafka: Produce ComplianceReportGenerated (past tense)<br/>Topic: auditandcompliance.compliance-events.v1<br/>Key: ProjectId | acks=all
        AC->>Kafka: Manual Commit(offset) ONLY AFTER SaveChangesAsync()

        Kafka->>PM: Consume ComplianceReportGenerated<br/>Topic: auditandcompliance.compliance-events.v1<br/>group.id: accessaudit-projectmanagement-cg (fresh CreateAsyncScope)
        PM->>PM: Load Project -> project.CompleteAudit()<br/>(DomExtracted -> AuditCompleted)<br/>SaveChangesAsync() -> projectmanagement.Projects
        PM->>Kafka: Produce ProjectAuditCompleted<br/>Topic: projectmanagement.audit-events.v1 | Key: ProjectId
        PM->>Kafka: Manual Commit(offset) ONLY AFTER SaveChangesAsync()

    else Business Rejection Path — Domain Invariant Violated (e.g., WcagVersion = "3.0" or EmptyDom)
        AC->>AC: Catch DomainException (UnsupportedWcagVersionException /<br/>EmptyDomException / ComplianceReportPolicyRestrictedException)<br/>Do NOT route business rejections to .dlq!
        AC->>Kafka: Produce ComplianceEvaluationFailed (past tense)<br/>Topic: auditandcompliance.compliance-events.v1<br/>Key: ProjectId | errorCode: audit.unsupported_wcag_version | acks=all
        AC->>Kafka: Manual Commit(offset) AFTER publishing failure event

        Kafka->>PM: Consume ComplianceEvaluationFailed<br/>Topic: auditandcompliance.compliance-events.v1<br/>group.id: accessaudit-projectmanagement-cg (fresh CreateAsyncScope)
        PM->>PM: Load Project -> project.FailAudit()<br/>(DomExtracted -> AuditFailed)<br/>SaveChangesAsync() -> projectmanagement.Projects
        PM->>Kafka: Produce ProjectAuditFailed<br/>Topic: projectmanagement.audit-events.v1 | Key: ProjectId
        PM->>Kafka: Manual Commit(offset) ONLY AFTER SaveChangesAsync()

    else Error Path (Poison Pill) — Broken JSON or Missing Required IDs
        AC->>AC: JsonException / ProjectId == Guid.Empty<br/>Non-retriable -> 0 retries!
        AC->>DLQ: Produce raw unchanged bytes + x-original-* & x-exception-* headers<br/>Topic: projectmanagement.audit-events.v1.dlq<br/>Key: original Key | acks=all
        DLQ-->>AC: ACK confirmed (message safe in .dlq)
        AC->>Kafka: Manual Commit(offset) AFTER .dlq ACK<br/>(Partition unblocked — no Head-of-Line Blocking!)
    end
```

> **Note on `ProjectManagement` consumer Poison Pills:** If `ProjectManagement` receives broken JSON on `auditandcompliance.compliance-events.v1`, it follows the identical Poison Pill rule: 0 retries → `auditandcompliance.compliance-events.v1.dlq` (`acks = all`) → manual `Commit(offset)` only after `.dlq` ACK.

---

## Part 2 — Service Integration Description & Topic Topology Table

### 2.1 Step-by-Step Process Execution

1. **Process Trigger (HTTP Entry Point):**
   - A client or headless browser scraper submits a captured DOM tree and screenshot paths to `ProjectManagement` via `POST /api/v1/projects/{projectId}/dom-captures` *(note: the current Lab 4/5 prototype route in `ProjectsController.cs` is `POST /api/projects/{projectId}/captures`)* with `Idempotency-Key` and `correlation-id` / W3C `traceparent` headers.
   - Precondition: The target `Project` exists in `projectmanagement.Projects`, has a valid `WcagVersion` (`"2.0"`, `"2.1"`, or `"2.2"`) configured via `SelectAuditParameters` (if `Project.WcagVersion` is still `null`, reject the capture command before publishing — never emit a `null` `WcagVersion`), and the tenant holds an active entitlement synced locally from `AccountAndBilling`.
2. **Producer Local Persistence & Fact Emission (`ProjectManagement`):**
   - `ExtractDomAndCaptureScreenshotsCommandHandler` loads the tracked `Project`, invokes `project.AddAuditScope(dom, screenshotReferences)` and `project.ExtractDom()` (`Registered → DomExtracted`), and commits `projectmanagement.Projects` and `projectmanagement.AuditScopes` in a single `SaveChangesAsync()`.
   - `ProjectManagement` publishes the past-tense integration event `AuditScopeCaptured` to `projectmanagement.audit-events.v1` with `Key = ProjectId` (carrying a full snapshot of `WebsiteUrl`, `WcagVersion`, `DomSnapshot`, and `ScreenshotReferences`) and immediately returns HTTP `201 Created` / `202 Accepted` to the client.
3. **Asynchronous WCAG Evaluation (`AuditAndCompliance`):**
   - `AuditScopeCapturedConsumer` (`BackgroundService`, `group.id = "accessaudit-auditandcompliance-cg"`, `EnableAutoCommit = false`, `EnableAutoOffsetStore = false`) polls `projectmanagement.audit-events.v1` and opens a fresh DI scope (`CreateAsyncScope()`) for every message. Because `projectmanagement.audit-events.v1` carries all lifecycle facts of the `Project` aggregate, the consumer inspects the `event-type` Kafka header first: it handles `accessaudit.projectmanagement.audit-scope-captured.v1` and safely skips + commits other valid lifecycle events (`project-audit-completed.v1`, `project-audit-failed.v1`).
   - **Happy Path:** Instantiates `ComplianceReport` via `IWcagScoringPolicy`, persists the aggregate to `auditandcompliance.ComplianceReports` via `SaveChangesAsync()`, publishes `ComplianceReportGenerated` to `auditandcompliance.compliance-events.v1` (`Key = ProjectId`), and **only after SQL commit succeeds** calls `_consumer.Commit(result)`.
   - **Business Rejection Path:** Domain invariant violations (`UnsupportedWcagVersionException`, `EmptyDomException`, `ComplianceReportPolicyRestrictedException`) are business outcomes, not infrastructure faults. `AuditAndCompliance` publishes `ComplianceEvaluationFailed` (including the exact Lab 5 `errorCode`) to `auditandcompliance.compliance-events.v1` (`Key = ProjectId`) and commits the offset.
   - **Poison Pill Path:** Deserialization errors (`JsonException`) or structurally invalid payloads (`ProjectId == Guid.Empty`) are non-retriable. With **0 retries**, the consumer writes the exact unchanged payload plus diagnostic `x-original-*` / `x-exception-*` headers to `projectmanagement.audit-events.v1.dlq` (`acks = all`), and calls `_consumer.Commit(result)` **only after** the `.dlq` write is confirmed.
   - **Transient Infrastructure Errors (e.g., SQL timeout, external AI `503`):** Retried briefly in-memory with Polly (e.g., 2 attempts with 200 ms delay to preserve per-`ProjectId` ordering) or routed to non-blocking retry topics (`projectmanagement.audit-events.v1.retry-5s` → `.retry-1m` → `.dlq`, documenting that non-blocking retry can relax strict ordering for the single affected `ProjectId` while keeping all other projects flowing).
4. **Lifecycle Closure & Dashboard Projection (`ProjectManagement`):**
   - `ComplianceOutcomeConsumer` (`BackgroundService`, `group.id = "accessaudit-projectmanagement-cg"`, `EnableAutoCommit = false`) consumes `auditandcompliance.compliance-events.v1` in a fresh `CreateAsyncScope()`, routing by the `event-type` Kafka header. If the loaded `Project` is already in a terminal state (`AuditCompleted` or `AuditFailed`) due to an At-Least-Once duplicate delivery (prior to the Lab 8 `InboxMessages` table), the consumer logs and commits without throwing `InvalidProjectAuditTransitionException`.
   - On `ComplianceReportGenerated`, it loads the tracked `Project`, executes `project.CompleteAudit()` (`DomExtracted → AuditCompleted`), persists the updated state and report summary projection in `projectmanagement` via `SaveChangesAsync()`, emits `ProjectAuditCompleted` to `projectmanagement.audit-events.v1` (`Key = ProjectId`), and calls manual `_consumer.Commit(result)`.
   - On `ComplianceEvaluationFailed`, it loads `Project`, executes `project.FailAudit()` (`DomExtracted → AuditFailed`), persists via `SaveChangesAsync()`, emits `ProjectAuditFailed` to `projectmanagement.audit-events.v1` (`Key = ProjectId`), and calls manual `_consumer.Commit(result)`.
5. **Subscription Entitlement Sync (`AccountAndBilling` → `ProjectManagement`):**
   - When `Subscription.ProcessPayment(true)` activates a plan behind the Payment Gateway ACL (`IPaymentGatewayPort`), `AccountAndBilling` saves to its target `accountandbilling.Subscriptions` table *(note: `AccountAndBilling` currently implements Domain + ACL; its EF Core `DbContext` is added alongside billing persistence)* and publishes `SubscriptionActivated` to the compacted topic `accountandbilling.subscription-snapshots.v1` (`Key = SubscriptionId`).
   - `ProjectManagement` (`group.id = "accessaudit-projectmanagement-entitlements-cg"`) updates its local entitlement table in `projectmanagement` via `SaveChangesAsync()` and then calls manual `_consumer.Commit(result)`. When a subscription is deleted (e.g., GDPR erasure), `AccountAndBilling` publishes a Kafka **Tombstone** (`Key = SubscriptionId`, `Value = null`) so every consumer deletes the local cached record before `delete.retention.ms` (`24h`) reclaims disk space.

### 2.2 Why Event-Driven Development + Apache Kafka (KRaft) Instead of Synchronous HTTP or RabbitMQ?

- **Eliminating Temporal Coupling:** WCAG DOM evaluation plus external LLM remediation (`AuditAndCompliance` → External AI/LLM ACL) can take seconds or experience transient rate limits (`503`). With synchronous HTTP alone, `ProjectManagement` holds client HTTP threads open and fails when `AuditAndCompliance` restarts. Emitting `AuditScopeCaptured` decouples capture ingestion from scoring availability.
- **Inversion of Dependencies & History Replay:** New downstream contexts (e.g., `AccessAudit.Analytics` for WCAG score trends across all historical audits, or `AccessAudit.Notifications` for developer Slack/email alerts) can join with their own `group.id` (`accessaudit-analytics-cg`) and replay past facts from `Offset = 0` with **zero changes** to `ProjectManagement` or `AuditAndCompliance`.
- **Why Apache Kafka (KRaft) over RabbitMQ (and Managed Alternatives):**
  - RabbitMQ deletes messages after `ACK` and fits transient Work Queues (e.g., one-off prioritized PDF export jobs), whereas AccessAudit needs a durable **Append-Only Commit Log**, strict per-`ProjectId` ordering (`Registered → DomExtracted → AuditCompleted | AuditFailed`), multiple independent consumer groups, and **Log Compaction** (`cleanup.policy = compact`) for `accountandbilling.subscription-snapshots.v1`.
  - Local development runs single-node **KRaft** (`apache/kafka:3.9.0`, no ZooKeeper) in `docker-compose.yml` with split advertised listeners (`kafka:29092` inside Docker, `localhost:9092` on host).
  - *Cloud/ops note:* In a managed Azure deployment without a dedicated Kafka ops team, Azure Event Hubs (Kafka-compatible API) or Redpanda are viable drop-in alternatives; for multi-month compliance audit archives on `delete` topics, Kafka **Tiered Storage** (`KIP-405`, `remote.storage.enable = true`, `local.retention.ms = 3d`) can offload cold segments to S3/Azure Blob (not applicable to `compact` topics).
- **Large DOM Payload Guard (Claim Check Pattern):** Kafka's default `message.max.bytes` is `1 MB`. Standard DOM snapshots (`< 512 KB`) travel inline inside `AuditScopeCapturedEvent.DomSnapshot` to prevent HTTP Callback Storms; if a future page capture exceeds `512 KB`, store the raw HTML in object storage (S3 / Azure Blob / MinIO) and pass an immutable URI + SHA-256 checksum instead of inflating broker segments.

### 2.3 Compact Topic Topology Table

| Topic | Producer | Partitions (Dev / Prod) | Partition Key | Durability (Prod) | Retention Policy | Consumer Groups (`group.id`) | `.dlq` Topic & Error Handling |
|---|---|---|---|---|---|---|---|
| `projectmanagement.audit-events.v1` | `ProjectManagement` | `3` / `12` | `ProjectId` *(Guid)* | `acks=all`, `RF=3`, `min.ISR=2`, `idempotence=true`, `unclean.leader.election=false` | `delete` (`14 days`) | `accessaudit-auditandcompliance-cg` *(future: `accessaudit-analytics-cg`, `accessaudit-notifications-cg`)* | `projectmanagement.audit-events.v1.dlq` (`delete`, `30 days`, SRE alert). Poison Pill (`JsonException`, empty IDs) → **0 retries** → `.dlq` (`acks=all`) → `Commit()`. Domain errors → `ComplianceEvaluationFailed` event (never `.dlq`). Transient DB/AI errors → bounded retry / `.retry-5s` → `.retry-1m` → `.dlq`. |
| `auditandcompliance.compliance-events.v1` | `AuditAndCompliance` | `3` / `12` | `ProjectId` *(Guid)* | `acks=all`, `RF=3`, `min.ISR=2`, `idempotence=true`, `unclean.leader.election=false` | `delete` (`30 days`) | `accessaudit-projectmanagement-cg` *(future: `accessaudit-analytics-cg`)* | `auditandcompliance.compliance-events.v1.dlq` (`delete`, `30 days`, SRE alert). Poison Pill → **0 retries** → `.dlq` (`acks=all`) → `Commit()`. Invalid state transition on duplicate/stale event → idempotency check (Lab 8 Inbox) or log + commit without blocking partition. |
| `accountandbilling.subscription-snapshots.v1` | `AccountAndBilling` | `3` / `6` | `SubscriptionId` *(Guid)* | `acks=all`, `RF=3`, `min.ISR=2`, `idempotence=true`, `unclean.leader.election=false` | `compact` (`delete.retention.ms = 24h`) + Tombstones (`Value = null`) | `accessaudit-projectmanagement-entitlements-cg` | `accountandbilling.subscription-snapshots.v1.dlq` (`delete`, `30 days`, SRE alert). Poison Pill → **0 retries** → `.dlq` (`acks=all`) → `Commit()`. Tombstone (`Value = null`) deletes local cached entitlement. (`AuditAndCompliance` does **not** subscribe — Separate Ways.) |

#### Partition Sizing, Lag & Rebalance Baseline
- **Partition math ($N = \max(T/p, T/c)$):** Assuming peak audit bursts of $T = 600\text{ msg/s}$ and single-consumer SQL + WCAG scoring throughput $c = 60\text{ msg/s}$, minimum parallelism is $600 / 60 = 10$ partitions; rounding up with headroom gives **$N = 12$ partitions in Prod** (divisible by 2, 3, 4, 6 replicas) and **$N = 3$ in local `docker-compose.yml`**. Never increase partitions on a live keyed topic (migrate to `.v2` instead).
- **Consumer Group Scaling & Rebalancing:** Active consumers per group never exceed $N$. Configure `PartitionAssignmentStrategy = PartitionAssignmentStrategy.CooperativeSticky` to avoid Stop-the-World rebalances, keep `max.poll.interval.ms = 300000` (5 min) well above bounded DB/HTTP timeouts (Lab 6), and alert on sustained **Consumer Lag** (`LogEndOffset - CommittedOffset`) growth rather than single spikes.
- **Dual-Write & Outbox Note:** Lab 10 calls the Kafka producer directly after `SaveChangesAsync()` so the Dual-Write gap can be demonstrated; Lab 8/11 replaces direct `ProduceAsync()` inside CQRS handlers with the **Transactional Outbox** (`OutboxMessages`) and consumer **Inbox** (`InboxMessages`, deduplicating by `EventId`) in each service's own SQL schema.

---

## Part 3 — Complete Data, Event & Rule Model for the AI Agent

> **Microservice Autonomy (`FF-05`):** Never create a shared `.Contracts` or `.Events` assembly referenced by multiple services. Each microservice declares its own local `public sealed record` inside `AccessAudit.<Service>.Application.IntegrationEvents` with the **exact same record names, property names, CLR types, and camelCase JSON serialization** (`JsonSerializerDefaults.Web` / `PropertyNamingPolicy = JsonNamingPolicy.CamelCase`).

### 3.1 Strict C# Event Contracts (Every Event in the Workflow: 4 Success Events + 2 Failure Events)

```csharp
// Service-local copy in each producer/consumer's Application.IntegrationEvents namespace
// (e.g., AccessAudit.ProjectManagement.Application.IntegrationEvents,
//  AccessAudit.AuditAndCompliance.Application.IntegrationEvents,
//  and AccessAudit.AccountAndBilling.Application.IntegrationEvents).
// Serialized with System.Text.Json camelCase; zero references to EF Core or Confluent.Kafka.

public static class IntegrationEventTypes
{
    public const string AuditScopeCaptured = "accessaudit.projectmanagement.audit-scope-captured.v1";
    public const string ProjectAuditCompleted = "accessaudit.projectmanagement.project-audit-completed.v1";
    public const string ProjectAuditFailed = "accessaudit.projectmanagement.project-audit-failed.v1";
    public const string ComplianceReportGenerated = "accessaudit.auditandcompliance.compliance-report-generated.v1";
    public const string ComplianceEvaluationFailed = "accessaudit.auditandcompliance.compliance-evaluation-failed.v1";
    public const string SubscriptionActivated = "accessaudit.accountandbilling.subscription-activated.v1";
}

/// <summary>
/// Success Event #1 — Produced by ProjectManagement on topic: projectmanagement.audit-events.v1
/// Kafka Message.Key = ProjectId.ToString("D")
/// </summary>
public sealed record AuditScopeCapturedEvent(
    Guid EventId,
    string EventType,
    DateTimeOffset OccurredOnUtc,
    string CorrelationId,
    string PartitionKey,
    Guid ProjectId,
    Guid AuditScopeId,
    string WebsiteUrl,
    string WcagVersion,
    string DomSnapshot,
    IReadOnlyList<string> ScreenshotReferences,
    DateTimeOffset CapturedAtUtc);

/// <summary>
/// Success Event #2 — Produced by AuditAndCompliance on topic: auditandcompliance.compliance-events.v1
/// Kafka Message.Key = ProjectId.ToString("D")
/// </summary>
public sealed record ComplianceReportGeneratedEvent(
    Guid EventId,
    string EventType,
    DateTimeOffset OccurredOnUtc,
    string CorrelationId,
    string PartitionKey,
    Guid ComplianceReportId,
    Guid ProjectId,
    Guid AuditScopeId,
    string WebsiteUrl,
    string WcagVersion,
    string Status,
    int AuditScore,
    int ViolationCount,
    string? AiRemediationSummary,
    DateTimeOffset EvaluatedAtUtc);

/// <summary>
/// Business Failure Event #3 — Produced by AuditAndCompliance on topic: auditandcompliance.compliance-events.v1
/// Kafka Message.Key = ProjectId.ToString("D")
/// Published on domain/policy rejections (NEVER sent to technical .dlq).
/// </summary>
public sealed record ComplianceEvaluationFailedEvent(
    Guid EventId,
    string EventType,
    DateTimeOffset OccurredOnUtc,
    string CorrelationId,
    string PartitionKey,
    Guid ProjectId,
    Guid AuditScopeId,
    string WebsiteUrl,
    string RequestedWcagVersion,
    string ErrorCode,
    string FailureReason,
    DateTimeOffset FailedAtUtc);

/// <summary>
/// Success Event #4 (Terminal Lifecycle Fact) — Produced by ProjectManagement on topic: projectmanagement.audit-events.v1
/// Kafka Message.Key = ProjectId.ToString("D")
/// </summary>
public sealed record ProjectAuditCompletedEvent(
    Guid EventId,
    string EventType,
    DateTimeOffset OccurredOnUtc,
    string CorrelationId,
    string PartitionKey,
    Guid ProjectId,
    Guid AuditScopeId,
    Guid ComplianceReportId,
    string WebsiteUrl,
    string WcagVersion,
    int AuditScore,
    int ViolationCount,
    DateTimeOffset CompletedAtUtc);

/// <summary>
/// Failure Lifecycle Fact #5 — Produced by ProjectManagement on topic: projectmanagement.audit-events.v1
/// Kafka Message.Key = ProjectId.ToString("D")
/// </summary>
public sealed record ProjectAuditFailedEvent(
    Guid EventId,
    string EventType,
    DateTimeOffset OccurredOnUtc,
    string CorrelationId,
    string PartitionKey,
    Guid ProjectId,
    Guid AuditScopeId,
    string WebsiteUrl,
    string RequestedWcagVersion,
    string ErrorCode,
    string FailureReason,
    DateTimeOffset FailedAtUtc);

/// <summary>
/// Success Event #6 (Entitlement Snapshot) — Produced by AccountAndBilling on topic: accountandbilling.subscription-snapshots.v1
/// Kafka Message.Key = SubscriptionId.ToString("D") (cleanup.policy = compact; send Value = null Tombstone on deletion)
/// </summary>
public sealed record SubscriptionActivatedEvent(
    Guid EventId,
    string EventType,
    DateTimeOffset OccurredOnUtc,
    string CorrelationId,
    string PartitionKey,
    Guid SubscriptionId,
    Guid UserId,
    bool IsActive,
    decimal PaidAmount,
    string Currency,
    string GatewayTransactionId,
    DateTimeOffset ActivatedAtUtc);
```

#### Field Constraints & Domain Alignment
| Event | Mandatory Invariants & Value Object Alignment |
|---|---|
| `AuditScopeCapturedEvent` | `ProjectId != Guid.Empty`, `AuditScopeId != Guid.Empty`, `WebsiteUrl` valid `http://`/`https://` (`WebsiteUrl` VO), `WcagVersion` in `{"2.0","2.1","2.2"}` (`WcagVersion` VO), `DomSnapshot` non-empty (`AuditScope`), `PartitionKey == ProjectId.ToString("D")`. |
| `ComplianceReportGeneratedEvent` | `ComplianceReportId != Guid.Empty`, `Status == "Completed"`, `AuditScore` in `0..100` (`AuditScore` VO), `ViolationCount >= 0`, `AiRemediationSummary` nullable (`string?`), `PartitionKey == ProjectId.ToString("D")`. |
| `ComplianceEvaluationFailedEvent` | `ErrorCode` matches Lab 5 RFC 9457 domain codes (`audit.unsupported_wcag_version`, `audit.empty_dom`, `compliance.report_policy_restricted`), `FailureReason` non-empty without stack traces/secrets, `PartitionKey == ProjectId.ToString("D")`. |
| `ProjectAuditCompletedEvent` | `ProjectId != Guid.Empty`, `ComplianceReportId != Guid.Empty`, `AuditScore` in `0..100`, emitted only after `Project.CompleteAudit()` (`State == AuditCompleted`), `PartitionKey == ProjectId.ToString("D")`. |
| `ProjectAuditFailedEvent` | `ProjectId != Guid.Empty`, `ErrorCode` non-empty RFC 9457 code, emitted only after `Project.FailAudit()` (`State == AuditFailed`), `PartitionKey == ProjectId.ToString("D")`. |
| `SubscriptionActivatedEvent` | `SubscriptionId != Guid.Empty`, `UserId != Guid.Empty`, `PaidAmount >= 0` (`MoneyAmount.Value`), `Currency` 3-letter uppercase ISO-4217 (`MoneyAmount.Currency`), `GatewayTransactionId` opaque ref (never raw card PAN per Lab 3 ACL `FF-04`), `PartitionKey == SubscriptionId.ToString("D")`. |

---

### 3.2 Sample JSON Payloads (Self-Contained Business Snapshots)

#### 1. `AuditScopeCapturedEvent` (Success Event #1)
- **Topic:** `projectmanagement.audit-events.v1`
- **Kafka Key:** `"7c9e6679-7425-40de-944b-e07fc1f90ae7"`
- **Kafka Headers:** `correlation-id: corr-7c9e6679-01`, `event-type: accessaudit.projectmanagement.audit-scope-captured.v1`

```json
{
  "eventId": "01939b4e-7c12-7a40-9f11-82c41e0091a2",
  "eventType": "accessaudit.projectmanagement.audit-scope-captured.v1",
  "occurredOnUtc": "2026-12-20T15:10:04.120Z",
  "correlationId": "corr-7c9e6679-01",
  "partitionKey": "7c9e6679-7425-40de-944b-e07fc1f90ae7",
  "projectId": "7c9e6679-7425-40de-944b-e07fc1f90ae7",
  "auditScopeId": "9cf56a07-082f-43d5-a153-4a49fa6509a7",
  "websiteUrl": "https://ready.example.com",
  "wcagVersion": "2.2",
  "domSnapshot": "<html lang=\"en\"><head><title>AccessAudit Portal</title></head><body><h1>Dashboard</h1><img src=\"hero.png\" alt=\"Hero banner\" /></body></html>",
  "screenshotReferences": [
    "captures/7c9e6679/home.png",
    "captures/7c9e6679/navigation.png"
  ],
  "capturedAtUtc": "2026-12-20T15:10:03.980Z"
}
```

#### 2. `ComplianceReportGeneratedEvent` (Success Event #2)
- **Topic:** `auditandcompliance.compliance-events.v1`
- **Kafka Key:** `"7c9e6679-7425-40de-944b-e07fc1f90ae7"`
- **Kafka Headers:** `correlation-id: corr-7c9e6679-01`, `event-type: accessaudit.auditandcompliance.compliance-report-generated.v1`

```json
{
  "eventId": "01939b4e-84c0-7b12-8a22-41d0f9b112c4",
  "eventType": "accessaudit.auditandcompliance.compliance-report-generated.v1",
  "occurredOnUtc": "2026-12-20T15:10:05.450Z",
  "correlationId": "corr-7c9e6679-01",
  "partitionKey": "7c9e6679-7425-40de-944b-e07fc1f90ae7",
  "complianceReportId": "d4e5f6a7-8901-4bcd-8ef0-123456789abc",
  "projectId": "7c9e6679-7425-40de-944b-e07fc1f90ae7",
  "auditScopeId": "9cf56a07-082f-43d5-a153-4a49fa6509a7",
  "websiteUrl": "https://ready.example.com",
  "wcagVersion": "2.2",
  "status": "Completed",
  "auditScore": 92,
  "violationCount": 2,
  "aiRemediationSummary": "Add explicit focus-visible styles to secondary navigation links and ensure 24x24px target size (WCAG 2.2 SC 2.5.8).",
  "evaluatedAtUtc": "2026-12-20T15:10:05.410Z"
}
```

#### 3. `ComplianceEvaluationFailedEvent` (Business Failure Event #3)
- **Topic:** `auditandcompliance.compliance-events.v1`
- **Kafka Key:** `"3b8a1120-9c44-4d1e-b102-9a8c7d6e5f40"`
- **Kafka Headers:** `correlation-id: corr-3b8a1120-02`, `event-type: accessaudit.auditandcompliance.compliance-evaluation-failed.v1`

```json
{
  "eventId": "01939b4f-1022-7c99-a451-77e2a00341f8",
  "eventType": "accessaudit.auditandcompliance.compliance-evaluation-failed.v1",
  "occurredOnUtc": "2026-12-20T15:12:18.305Z",
  "correlationId": "corr-3b8a1120-02",
  "partitionKey": "3b8a1120-9c44-4d1e-b102-9a8c7d6e5f40",
  "projectId": "3b8a1120-9c44-4d1e-b102-9a8c7d6e5f40",
  "auditScopeId": "a11b22c3-d4e5-46f7-8901-23456789abcd",
  "websiteUrl": "https://legacy.example.com",
  "requestedWcagVersion": "3.0",
  "errorCode": "audit.unsupported_wcag_version",
  "failureReason": "Supported WCAG versions are 2.0, 2.1 and 2.2. Attempted version: '3.0'.",
  "failedAtUtc": "2026-12-20T15:12:18.290Z"
}
```

#### 4. `ProjectAuditCompletedEvent` (Success Event #4 — Terminal Lifecycle Fact)
- **Topic:** `projectmanagement.audit-events.v1`
- **Kafka Key:** `"7c9e6679-7425-40de-944b-e07fc1f90ae7"`
- **Kafka Headers:** `correlation-id: corr-7c9e6679-01`, `event-type: accessaudit.projectmanagement.project-audit-completed.v1`

```json
{
  "eventId": "01939b4e-9015-7d20-b110-99a01c44e211",
  "eventType": "accessaudit.projectmanagement.project-audit-completed.v1",
  "occurredOnUtc": "2026-12-20T15:10:05.890Z",
  "correlationId": "corr-7c9e6679-01",
  "partitionKey": "7c9e6679-7425-40de-944b-e07fc1f90ae7",
  "projectId": "7c9e6679-7425-40de-944b-e07fc1f90ae7",
  "auditScopeId": "9cf56a07-082f-43d5-a153-4a49fa6509a7",
  "complianceReportId": "d4e5f6a7-8901-4bcd-8ef0-123456789abc",
  "websiteUrl": "https://ready.example.com",
  "wcagVersion": "2.2",
  "auditScore": 92,
  "violationCount": 2,
  "completedAtUtc": "2026-12-20T15:10:05.870Z"
}
```

#### 5. `ProjectAuditFailedEvent` (Failure Lifecycle Fact #5)
- **Topic:** `projectmanagement.audit-events.v1`
- **Kafka Key:** `"3b8a1120-9c44-4d1e-b102-9a8c7d6e5f40"`
- **Kafka Headers:** `correlation-id: corr-3b8a1120-02`, `event-type: accessaudit.projectmanagement.project-audit-failed.v1`

```json
{
  "eventId": "01939b4f-1680-7e44-c201-55b89d001122",
  "eventType": "accessaudit.projectmanagement.project-audit-failed.v1",
  "occurredOnUtc": "2026-12-20T15:12:18.610Z",
  "correlationId": "corr-3b8a1120-02",
  "partitionKey": "3b8a1120-9c44-4d1e-b102-9a8c7d6e5f40",
  "projectId": "3b8a1120-9c44-4d1e-b102-9a8c7d6e5f40",
  "auditScopeId": "a11b22c3-d4e5-46f7-8901-23456789abcd",
  "websiteUrl": "https://legacy.example.com",
  "requestedWcagVersion": "3.0",
  "errorCode": "audit.unsupported_wcag_version",
  "failureReason": "Supported WCAG versions are 2.0, 2.1 and 2.2. Attempted version: '3.0'.",
  "failedAtUtc": "2026-12-20T15:12:18.590Z"
}
```

#### 6. `SubscriptionActivatedEvent` (Success Event #6 — Compacted Snapshot)
- **Topic:** `accountandbilling.subscription-snapshots.v1`
- **Kafka Key:** `"5e2f901a-61b2-4e88-9012-cc4455667788"`
- **Kafka Headers:** `correlation-id: corr-5e2f901a-03`, `event-type: accessaudit.accountandbilling.subscription-activated.v1`

```json
{
  "eventId": "01939b4d-4410-7e11-9c03-112233445566",
  "eventType": "accessaudit.accountandbilling.subscription-activated.v1",
  "occurredOnUtc": "2026-12-20T15:05:00.840Z",
  "correlationId": "corr-5e2f901a-03",
  "partitionKey": "5e2f901a-61b2-4e88-9012-cc4455667788",
  "subscriptionId": "5e2f901a-61b2-4e88-9012-cc4455667788",
  "userId": "8f14e45f-ceea-467a-8a36-1d2c3b4a5e6f",
  "isActive": true,
  "paidAmount": 199.00,
  "currency": "PLN",
  "gatewayTransactionId": "pg_tx_20261220_00891",
  "activatedAtUtc": "2026-12-20T15:05:00.810Z"
}
```

#### 7. Dead Letter Topic (`.dlq`) Diagnostic Envelope Example
When a Poison Pill arrives on `projectmanagement.audit-events.v1` (e.g., corrupted JSON), the consumer preserves the **original Key and raw unchanged `value` bytes** and attaches mandatory diagnostic Kafka headers:

```json
{
  "topic": "projectmanagement.audit-events.v1.dlq",
  "key": "7c9e6679-7425-40de-944b-e07fc1f90ae7",
  "headers": {
    "x-original-topic": "projectmanagement.audit-events.v1",
    "x-original-partition": "1",
    "x-original-offset": "425",
    "x-consumer-group": "accessaudit-auditandcompliance-cg",
    "x-exception-type": "System.Text.Json.JsonException",
    "x-exception-message": "The JSON value could not be converted to System.Guid. Path: $.projectId",
    "x-failed-at-utc": "2026-12-20T15:14:02.410Z",
    "correlation-id": "corr-7c9e6679-99"
  },
  "value": "{\"eventId\":\"01939b4f-9999\",\"projectId\":\"NOT-A-GUID\",\"wcagVersion\":\"2.2\"}"
}
```

---

### 3.3 Mandatory Implementation Rules for the AI Agent

All generated Kafka producers, consumers, and configuration in `AccessAudit.*.Infrastructure.Messaging` **MUST** obey these 4 core rules (mirrored in root `AGENTS.md`):

1. **Deterministic Partition Key (`Message.Key = Partition Key`) & Producer Durability:** Always set `Message<string, string>.Key` to the owning aggregate ID (`ProjectId.ToString("D")` for `projectmanagement.audit-events.v1` and `auditandcompliance.compliance-events.v1`; `SubscriptionId.ToString("D")` for `accountandbilling.subscription-snapshots.v1`) — never `null` and never random `EventId`. Include `correlation-id` and `event-type` headers, and configure `Acks = Acks.All` with `EnableIdempotence = true`.
2. **Manual Offset Commit After DB Transaction (`At-Least-Once`):** Always configure `EnableAutoCommit = false`, `EnableAutoOffsetStore = false`, and `PartitionAssignmentStrategy = PartitionAssignmentStrategy.CooperativeSticky`. Call `_consumer.Commit(result)` **only after** `SaveChangesAsync()` succeeds in the consumer's local SQL schema (`projectmanagement` or `auditandcompliance`), never before.
3. **Fresh DI Scope Per Message in `BackgroundService`:** Every Kafka consumer `BackgroundService` must inject `IServiceScopeFactory` and open a new `await using var scope = _scopeFactory.CreateAsyncScope();` for each consumed message so `DbContext`, repositories, and command handlers are never captured as singletons or shared across messages.
4. **Strict Failure Routing (Poison Pill → `.dlq`, Business Rejection → Failure Event):** Catch non-retriable deserialization/schema errors (`JsonException`, empty required `Guid`s) with **0 retries**, produce the unchanged raw `Value` + `x-original-*` / `x-exception-*` diagnostic headers to `<topic>.dlq` using `Acks = Acks.All`, and call `_consumer.Commit(result)` **only after** `.dlq` acknowledges the write. Never send domain business rejections (`UnsupportedWcagVersionException`, `EmptyDomException`, etc.) to `.dlq` — publish `ComplianceEvaluationFailedEvent` instead.

> **Architecture & Outbox Guardrails (`FF-01`, `FF-03`, `FF-04`, `FF-05`):**
> - Keep `Confluent.Kafka` references and all concrete producer/consumer classes `internal sealed` strictly inside `AccessAudit.<Service>.Infrastructure.Messaging` (never in `*.Domain` or `*.Application`). Expose publishing to Application handlers via `IIntegrationEventPublisher` in `AccessAudit.<Service>.Application.Abstractions` (do not name it `*Port` in `AccountAndBilling` so `FF04_PaymentGatewayTypesStayInsideAcl` remains strictly scoped to Domain-only payment gateway ports).
> - Duplicate integration event `record` definitions locally per service (never add cross-service `<ProjectReference>`).
> - Consumers reading a multi-event aggregate topic (`projectmanagement.audit-events.v1` or `auditandcompliance.compliance-events.v1`) must dispatch by the `event-type` header and safely skip + commit valid unsubscribed event types without routing them to `.dlq`.
> - In Lab 10, the producer adapter may be invoked directly after `SaveChangesAsync()` to observe the Dual-Write failure mode; once the **Transactional Outbox** (`OutboxMessages`) is introduced in Lab 8/11, CQRS command handlers must **never** call `ProduceAsync` directly.

---

## Definition of Done — Lab 7 Checklist

- [x] **Workflow diagram (`docs/architecture/kafka-topology.md`, Part 1):** Mermaid `sequenceDiagram` connecting `AccountAndBilling`, `ProjectManagement`, and `AuditAndCompliance` via Apache Kafka (KRaft), showing Happy Path (`AuditScopeCaptured` → `ComplianceReportGenerated` → `ProjectAuditCompleted`), Business Rejection Path (`ComplianceEvaluationFailed` → `ProjectAuditFailed`), and Poison Pill Path (`.dlq`), with exact topic names, Partition Keys, past-tense event names, consumer `group.id`s, and manual `Commit()` after SQL `SaveChangesAsync()`.
- [x] **Integration description & compact topic table (Part 2):** Step-by-step explanation of triggers, DB persistence before `Commit()`, EDA & Kafka-vs-RabbitMQ rationale, partition sizing, and compact topic table covering `Topic | Producer | Partitions | Partition Key | Durability | Retention | Consumer Groups | .dlq & Error Handling`.
- [x] **Complete AI-ready data, event & rule model (Part 3):** Strict C# `record` contracts and full self-contained JSON snapshot payloads for every single event in the workflow (4 success events: `AuditScopeCapturedEvent`, `ComplianceReportGeneratedEvent`, `ProjectAuditCompletedEvent`, `SubscriptionActivatedEvent`; 2 failure events: `ComplianceEvaluationFailedEvent`, `ProjectAuditFailedEvent`), plus `.dlq` diagnostic envelope and 4 mandatory implementation rules synchronized with `AGENTS.md`.
