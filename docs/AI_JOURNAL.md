# AI working journal

## Step 1 – Solution skeleton
**Asked:** How to structure a .NET solution for a claims platform.
**Accepted:** Domain / Api / Tests split; modular monolith instead of microservices; SQLite for zero-setup.
**Challenged:** AI proposed .NET 8. I checked Microsoft's support policy: .NET 8 and 9 reached end of support on 10 Nov 2026. Switched to .NET 10 LTS (supported to Nov 2028) and pinned it with global.json.
**Why:** Domain rules testable without a DB; one team + 3h build doesn't justify microservices; a new platform shouldn't start on an unsupported runtime.
**Security:** Build flagged NU1903 – transitive dependency Microsoft.Bcl.Cryptography 10.0.2 has a high-severity CVE.
Pinned a patched version directly. Treat NuGet Audit warnings as must-fix (insurance = regulated data).
**Fixed:** Pasted an example snippet above the namespace → 3 compiler errors (CS8956/CS9348/CS0246),
all from line 1. Learned: fix the first error first; one mistake cascades.
## Step 4a – Persistence
**Accepted:** EF Core + SQLite (zero setup); enums stored as strings; unique index for idempotency; Version as concurrency token.
**Learned:** EF treats a new child with a code-assigned Guid as an existing row (UPDATE instead of INSERT) → ValueGeneratedNever().
**Shortcut:** EnsureCreated instead of migrations – prod would run EF migrations in the pipeline.
## Step 4b – Read API
**Accepted:** DTOs separate from entities; ProblemDetails for all errors (422 rule / 409 conflict / 404 / 500);
paging with clamped page size; AsNoTracking for reads; OpenAPI as the frontend contract.
**Challenged:** .NET 9+ template has no Swagger UI anymore – added SwaggerUI package on top of built-in OpenAPI.
**Caught:** OpenAPI showed enums as integer while the API returned strings – contract/implementation mismatch.
Cause: built-in OpenAPI reads HTTP JSON options, not MVC's AddJsonOptions. Fixed with ConfigureHttpJsonOptions.
Why it matters: frontend types generated from the contract would have been wrong.
**Caught:** Dates from SQLite came back without 'Z' (Kind=Unspecified) → browsers in UTC+8 would show times 8h off.
Fixed with a UTC value converter via ConfigureConventions.

**Debugged:** Submit returned 400 → inspected inputs → $pol was empty. Windows PowerShell 5.1 passes a JSON array
as one object through the pipeline; wrapping the call in () unrolls it. Bug was in the test script, not the API.
## Step 6b – Kafka
**Accepted:** Kafka behind IEventPublisher; config switch InMemory/Kafka; key = ClaimId → per-claim ordering (verified: all events of one claim on partition 1).
**Accepted:** Producer acks=all + idempotence; consumer manual commit after handling (at-least-once) + DLQ after 3 tries.
**Observed:** With Kafka down, the API kept accepting claims; events waited in the outbox and drained on recovery.
**Fixed:** docker-compose.yml/.gitignore accidentally moved into docs/; appsetting.Kafka.json typo meant Kafka config silently not loaded.
## Step 7 – Dashboards
**Decision:** Exposure = sum of reserves on open claims, reported PER CURRENCY (no FX source → no fake regional total).
**Decision:** Workload = unassigned, SLA breaches (>2d), ageing, per-handler load and decision speed.
**Shortcut:** computed on read, sums in memory (SQLite can't aggregate decimals) → at scale: read model from Kafka events (CQRS).
## Step 8 – Integration tests
**Result:** 21/21 green in ~9s (domain + API).
**Accepted:** WebApplicationFactory, temp SQLite per run, in-memory bus (no Docker needed for tests).
**Accepted:** Race test with Task.WhenAll; async notification asserted by polling (eventual consistency).
**Fixed:** EF warned about SingleQuery with two collection Includes (cartesian explosion) → AsSplitQuery.
**Fixed:** Build failed with "file locked by Claims.Api" → stop the running API before building on Windows.
## Step 9b – Claimant pages
**Decision:** One shared ClaimPage for both audiences; buttons come from server allowedActions, staff-only fields arrive null → UI has no business rules.
**Accepted:** Reactive form; claim type derived from the chosen policy; max date = today (mirrors domain rule).
**Accepted:** Idempotency key generated once per form → double-click/retry returns the same claim.
**Accepted:** 409 → show message + reload latest; every command returns fresh server state.
## Step 10 – Staff pages
**Decision:** Staff reuse the same ClaimPage – allowedActions turns on pick up / reserve / approve / reject / settle.
**Decision:** Queue defaults to Unassigned, oldest first, SLA breaches in red; manager-only market filter (backend enforces scoping).
**Decision:** Dashboard loads workload + exposure in parallel (forkJoin); exposure tiles per currency.
**Fixed:** Angular currency pipe printed "MYR60,000.00" → MoneyPipe ("MYR 60,000.00", currency mandatory).
**Fixed:** Angular strips whitespace between tags → timeline date glued to action; fixed with CSS margin.
**Tested live:** Raj vs Mei Ling pick-up race in two browsers → Mei Ling got 422 "already assigned to Raj Kumar".
**Fixed:** her page stayed stale (only 409 triggered reload) → reload on 409 OR 422.