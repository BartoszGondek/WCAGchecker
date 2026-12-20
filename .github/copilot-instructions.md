# Copilot Instructions: AccessAudit

The complete rules are in [`AGENTS.md`](../AGENTS.md) in the repository root. Read it before suggesting code. The essentials:

- The files in `docs/architecture/` and `docs/contracts/` are the single source of truth. Do not invent behavior that they do not define.
- Work Plan → Red → Green: plan, failing test, smallest implementation.
- Domain has no dependencies and no public setters. Application knows only Domain and its ports. `DbContext`, repositories, handlers and `Infrastructure/Acl` types are `internal sealed`.
- Commands use tracked aggregates and domain methods. Queries use `.AsNoTracking()` and return DTOs.
- Foreign `Gateway*Dto` types never leave `AccessAudit.AccountAndBilling.Infrastructure.Acl`. Use `CultureInfo.InvariantCulture`.
- Services never reference each other's projects or database schemas.
- Every `POST` requires `Idempotency-Key`. Errors are `application/problem+json` with `errorCode`.
- Kafka messaging follows `docs/architecture/kafka-topology.md`: set `Message.Key = Partition Key` (aggregate ID), `Acks = All`, `EnableAutoCommit = false` (commit only after `SaveChangesAsync()`), fresh `CreateAsyncScope()` per message in `BackgroundService`, and route deserialization Poison Pills to `.dlq` (never business rejections).
- Integration tests use Testcontainers. Never use an in-memory database or mocked repositories in them.
- Verify with `dotnet build AccessAudit.sln` and `dotnet test AccessAudit.sln`. Warnings are errors.
