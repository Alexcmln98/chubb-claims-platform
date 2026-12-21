# Architecture & decisions

## 1. How I read the problem

| Who | Pain today (brief) | What v1 must give them |
|---|---|---|
| Claimant | Phone/email, waits with no visibility | Lodge a claim, see status + timeline, answer questions, receive the decision |
| Claims handler | Shared inboxes and spreadsheets | One queue with clear ownership; actions that enforce the process |
| Manager | No real-time picture of outstanding claims or liability | Workload/SLA view and outstanding exposure |

**Prioritisation (backend first, as the brief asks):**
1. A correct claim lifecycle: state machine + business rules, unit-tested without a database.
2. Reliable events: no lost or phantom events, so downstream systems can trust them.
3. Security and data scoping: claimants see only their own claims, handlers only their market.
4. Workload + exposure read models.
5. A thin Angular UI proving both journeys end to end.

**Deliberately out of scope:** document upload, real identity provider, payments integration, FX conversion, fraud scoring, email/SMS delivery, configurable SLAs per market, localisation.

---

## 2. Technology choices

| Choice | Why | Alternative considered |
|---|---|---|
| **.NET 10 (LTS)** | Current long-term-support release (supported to Nov 2028). .NET 8 and 9 reached end of support on 10 Nov 2026; a new insurance platform should not start on an unsupported runtime. Pinned with `global.json`. | Spring Boot: equally valid per the brief; .NET matches my experience so I can defend every line. |
| **EF Core + SQLite** | Zero setup for reviewers. Swapping to SQL Server/Postgres is a provider + connection-string change. | SQL Server in Docker: more realistic, more setup. |
| **Kafka (KRaft, single broker)** | The brief's platforms use Kafka. Retained log → many independent consumer groups + replay. | RabbitMQ: good for task queues, but messages are gone once consumed. |
| **Angular 22** | Required. Signals + zoneless + OnPush are the v22 defaults; async state lives in signals. | – |

---

## 3. Domain model

```mermaid
erDiagram
    USER ||--o{ POLICY : holds
    POLICY ||--o{ CLAIM : "claimed against"
    USER ||--o{ CLAIM : "assigned handler"
    CLAIM ||--o{ INFORMATION_REQUEST : has
    CLAIM ||--o{ CLAIM_ACTIVITY : "audit trail"
    CLAIM ||--o{ OUTBOX_MESSAGE : emits
    USER ||--o{ NOTIFICATION : receives
```

- **Claim is the aggregate root.** Every state change is a method on it (`Submit`, `Assign`, `RequestInformation`, `ProvideInformation`, `SetReserve`, `Approve`, `Reject`, `Settle`). Properties have private setters; controllers cannot set `Status`.
- **Policy terms are snapshotted** onto the claim at submission (sum insured, excess, currency, market), so a later policy change cannot silently alter an open claim.
- **Reserve** = what we still expect to pay. Initial reserve = claimant estimate capped at sum insured; the handler refines it; on approval it becomes the approved amount; settlement or rejection sets it to 0. **Exposure = Σ reserve of open claims.**
- **Authority limit:** a handler can only approve up to their limit; above it a manager must approve (four-eyes control).
- **Audit trail:** every method writes a `ClaimActivity`. Reserve changes are flagged internal and hidden from claimants.
- **Time is injected** (`DateTime now` / `TimeProvider`), so rules are deterministic in tests.

### State machine
```mermaid
stateDiagram-v2
    [*] --> Submitted
    Submitted --> InReview: assign / pick up
    InReview --> AwaitingInformation: request info
    AwaitingInformation --> InReview: claimant responds
    InReview --> Approved: approve (≤ authority limit)
    InReview --> Rejected: reject (reason required)
    AwaitingInformation --> Rejected: reject
    Approved --> Settled: settle (payment reference)
    Rejected --> [*]
    Settled --> [*]
```

---

## 4. Service boundaries: a modular monolith with seams

**Decision:** one deployable API plus a framework-free `Claims.Domain` project. The notification consumer runs in-process but talks to the rest of the system **only through events**.

**Why not microservices now?** One team, one database and a 3-hour build: splitting adds network calls, distributed transactions and deployment overhead, and gives nothing back yet. The seams already exist:
- the domain has no framework dependencies;
- the notification consumer only consumes `claims.events`, so it can move to its own service unchanged;
- dashboards are read models that could be rebuilt from the same events.

**What would trigger a split:** independent scaling (e.g. claim intake spikes after a flood), a different team owning a capability (payments, fraud), or different data/SLA needs.

---

## 5. REST vs Kafka

| Interaction | Transport | Why |
|---|---|---|
| User commands (submit, assign, approve, …) | **REST, synchronous** | The user needs an immediate answer: validation, "already assigned", authority limit, the new claim number. |
| User queries (lists, detail, dashboards) | **REST** | Request/response by nature. |
| "Something happened to a claim" | **Kafka** `claims.events`, key = ClaimId | Fan-out to any number of consumers (notifications today; payments, fraud, finance/reporting tomorrow) without the API knowing or waiting for them. |
| Notification delivery | **Kafka consumer** → notifications table | Slow or failing channels must never block or fail a claim decision. |

**Rule of thumb:** *commands that need an answer are REST; facts the rest of the business reacts to are events.*

### Reliability: the transactional outbox
The dual-write problem: "saved to the DB, then crashed before publishing" (lost event) or "published, then the DB rolled back" (phantom event).

- `ClaimsDbContext.SaveChangesAsync` turns the claim's pending events into `OutboxMessage` rows **in the same SQL transaction** as the claim change.
- `OutboxPublisher` (background service, every 500 ms) publishes unsent rows (`acks=all`, idempotent producer) and marks them published. It stops at the first failure so later events for a claim are never sent before earlier ones.
- Result: **at-least-once** delivery. Kafka downtime does not block claim intake; events wait in the outbox and drain on recovery (verified by stopping the broker).

### Consumers
- **Idempotent:** the projector stores `(EventId, Consumer)` in `ProcessedEvents` in the same transaction as its own writes. A redelivered event is skipped.
- **Manual commit after handling:** a crash before commit means redelivery, never loss.
- **Retries + dead-letter:** 3 attempts with backoff, then `claims.events.dlq`, so one poison message doesn't block the partition.
- **Ordering:** key = ClaimId → one partition per claim (verified in Kafka UI: all events of one claim on the same partition, in order).

### Event catalogue (`claims.events`, schemaVersion 1)
`ClaimSubmitted`, `ClaimAssigned`, `InformationRequested`, `InformationProvided`, `ReserveChanged`, `ClaimApproved`, `ClaimRejected`, `ClaimSettled`.
Envelope: `eventId, type, schemaVersion, claimId, claimNumber, claimantId, handlerId, market, occurredAt, data{…, currency}`.

### Transport switch
`Messaging:Transport = InMemory` (default) uses an in-process channel with the same publish/consume shape, so the app and the tests run without Docker. `dotnet run --launch-profile kafka` loads `appsettings.Kafka.json` and uses the real broker. The rest of the code sees only `IEventPublisher`.

---

## 6. Concurrency and idempotency
- **Two handlers pick up the same claim.** Depending on timing, the loser gets **409** (EF concurrency token `Claim.Version`) or **422** (domain rule "already assigned"). The UI shows the message and reloads the latest state. Covered by an integration test and demonstrated live in two browsers.
- **Double-submit / network retry.** The Angular form generates one `Idempotency-Key` per form. A unique index on `(ClaimantId, SubmissionKey)` makes the server return the existing claim instead of creating a duplicate.

---

## 7. Security model
- JWT carrying `sub`, `role`, `market`; `[Authorize(Roles = …)]` per endpoint.
- **Scoping in the query (`VisibleTo`)**, not just the UI: claimants → own claims, handlers → own market, managers → all.
- Someone else's claim returns **404, not 403**, so we don't confirm that it exists.
- The domain re-checks "assigned handler or manager" on every command; the UI's `allowedActions` is a hint, not the boundary.
- Staff-only data (reserve, internal timeline notes) is stripped server-side for claimants.
- The user is reloaded from the DB per request, so a lowered authority limit applies immediately, not at token expiry.
- Login returns the same message for unknown email and wrong password (no user enumeration).
- *Demo shortcuts:* local password hashes, symmetric signing key in config, token in `sessionStorage`. Production: Entra ID (staff) / Entra External ID (claimants), MSAL in Angular, keys in Key Vault.

---

## 8. Frontend: one Angular app, two audiences
- `/claimant/**` and `/staff/**` are separate **lazy-loaded** route areas guarded by `canMatch` + role guard. A claimant's browser never downloads the staff code.
- `core/` (auth, interceptor, guards, typed API client, notification polling, models) and `shared/` (shell, claim page, status badge, money pipe) are used by both.
- **One `ClaimPage` for both audiences.** Buttons come from the server's `allowedActions`; staff-only fields arrive as `null`. The UI contains no business rules and cannot drift from the backend.
- Every command returns the fresh claim; the page renders server truth. 409/422 → show the message and reload.
- **One error shape** (ProblemDetails) → one `errorMessage()` helper.
- **Money is always shown with its currency** (`MoneyPipe`: `MYR 60,000.00`).

### Contract: who owns it?
The **backend owns the contract** and publishes it as OpenAPI. Found and fixed one drift during the build: enums were documented as integers while the API returned strings (the OpenAPI generator reads different JSON options from MVC). TypeScript models are currently hand-mirrored; next step is generating them from `/openapi/v1.json` in CI and failing the build on drift.

### Async across both tiers
- Backend → backend: outbox + Kafka.
- Backend → browser: notifications are written by the consumer about a second after the action. The UI polls every 10 s and re-polls ~1 s after each action. Trade-off: simple and works through any proxy. Next step: SSE or SignalR pushed from the consumer.

---

## 9. What a handler and a manager see
**Workload** (`/api/dashboard/workload`): unassigned count, SLA breaches (unassigned > 2 days), oldest unassigned, open claims by status, ageing buckets, and per handler: open / in review / awaiting info / approved-unpaid / oldest / reserve held / closed in 30 days / average days to decision.

**Exposure** (`/api/dashboard/exposure`): outstanding reserve **per currency**, split by market × line, the approved-but-unpaid part, and the five largest open reserves.
*Why per currency?* Six markets → six currencies. Adding MYR to SGD without an FX source would give a wrong number; a regional total needs a rates service.

---

## 10. Bugs and pitfalls found during the build
| Found | Fix |
|---|---|
| EF treats a new child entity with a code-assigned Guid as an existing row (UPDATE instead of INSERT) | `ValueGeneratedNever()` on `Claim.Id` / `InformationRequest.Id` |
| SQLite returns DateTimes without a time zone → browsers in UTC+8 would show times 8 h off | UTC value converter via `ConfigureConventions` |
| OpenAPI documented enums as integers; API returned strings | `ConfigureHttpJsonOptions` with the string-enum converter |
| Transitive dependency with a high-severity CVE (NuGet audit NU1903) | Pinned a patched version directly; build kept at zero vulnerability warnings |
| EF warned about a single query with two collection includes | `AsSplitQuery()` |
| Stale claim page after losing a pick-up race (only 409 triggered a reload) | Reload on 409 and 422 |

---

## 11. Shortcuts taken (and what I'd do instead)
| Shortcut | Production answer |
|---|---|
| SQLite + `EnsureCreated` | SQL Server / Postgres, EF migrations run in the pipeline |
| Dashboard sums in memory (SQLite can't aggregate decimals in SQL) | SQL-side aggregation, or a read model fed by the same events (CQRS) |
| Notification consumer in-process | Separate service/deployment, same code |
| Generic `data` dictionary on events | Typed events + Schema Registry (Avro/Protobuf) with compatibility rules |
| Notifications by polling | SSE / SignalR push |
| Hand-written TypeScript models | Generated from OpenAPI in CI |
| Demo JWT login, key in config | Entra ID / External ID, MSAL, Key Vault |
| Random claim-number suffix (unique index catches collisions) | DB sequence per market |
| Single outbox poller | `SELECT … FOR UPDATE SKIP LOCKED` for multiple instances, or CDC (Debezium) |
| No document upload | Blob storage with pre-signed upload URLs; virus scan triggered by an event |
| No FX | Rates service; regional exposure in a base currency |
| No observability | OpenTelemetry traces across HTTP → outbox → Kafka → consumer (trace id in message headers), structured logs |
