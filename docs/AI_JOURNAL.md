# AI working journal

## Summary
- **Tooling:** Claude (architecture discussion, code generation, explanations, debugging help), VS Code, .NET 10 SDK, Angular CLI 22, Docker Desktop.
- **How I worked:** asked the AI to propose a step-by-step plan, then built it one step at a time. For each step I asked *why* before accepting, ran and tested it (unit/integration tests, PowerShell API calls, browser, Kafka UI) and committed only when it worked.
- **Where I directed / overrode the AI:**
  - Rejected the original "unzip a finished solution" approach; rebuilt it step by step so I understand and can defend every part.
  - Runtime: the AI first proposed .NET 8; when my machine showed SDK 9.0 we checked Microsoft's support policy (both end-of-support 10 Nov 2026) → moved to .NET 10 LTS, pinned with `global.json`.
  - Stale UI after losing the pick-up race: I tested the race live in two browsers, saw the losing page stay stale → reload on 422 as well as 409.
- **Bugs surfaced by running the code** (I ran it and shared the output; the AI diagnosed the cause; I applied and re-tested the fix): NuGet CVE warning, OpenAPI enum mismatch, SQLite dates without UTC, EF split-query warning, Windows PowerShell array quirk, Angular currency/whitespace formatting.
- **My own mistakes, kept honest:** pasted a snippet above the namespace, files placed in the wrong folder (`docker-compose.yml`, `.gitignore`, `README.md`), a file-name typo (`appsetting.Kafka.json`), unsaved files before building.
- **Time spent on the build:** <!-- TODO: your honest number, e.g. "~X hours over N days, including learning time" -->

---

## Step 1 – Solution skeleton
**Asked:** How to structure a .NET solution for a claims platform, and why.
**Accepted:** Domain / Api / Tests split (domain has no framework dependencies → rules testable without a DB); modular monolith instead of microservices (one team, time-boxed build); SQLite for zero-setup review.
**Overrode:** AI initially proposed .NET 8. My SDK showed 9.0; checking Microsoft's support policy showed .NET 8 and 9 both reached end of support on 10 Nov 2026 → switched to .NET 10 LTS (supported to Nov 2028), pinned with `global.json`.
**Security:** Build flagged NU1903 – transitive dependency `Microsoft.Bcl.Cryptography` 10.0.2 with a high-severity advisory. Pinned a patched version directly. Rule I'm keeping: NuGet Audit warnings are must-fix (insurance = regulated data).

## Step 2 – Domain model (Claim aggregate + state machine)
**Asked:** What the core entities are and how a claim moves through its lifecycle.
**Accepted:** Claim as an aggregate with private setters; every change goes through a method (check rules → change state → audit log → raise event).
**Accepted (insurance rules):** policy terms snapshotted onto the claim; reserve = expected payout (sum of reserves = exposure); handler authority limit with manager override (four-eyes); rejection requires a reason.
**Accepted:** time passed in as a parameter so tests are deterministic.
**Fixed (my mistake):** pasted an example snippet above the namespace → 3 compiler errors (CS8956/CS9348/CS0246), all from line 1. Learned: fix the first error first; one mistake cascades.
<!-- TODO (optional): anything you questioned, e.g. claim-number format / random suffix -->

## Step 3 – Domain unit tests
**Accepted:** one xUnit test per business rule, fixed clock, fresh instance per test, boundary values (approve 25,000 vs a 20,000 limit).
**Verified:** temporarily broke the authority-limit rule (`* 2`) → the test went red → reverted. Confirms the tests actually guard the rule.
**Learned:** how `Assert.Throws` works (lambda runs inside its try/catch) and why the lambda is needed.

## Step 4a – Persistence
**Accepted:** EF Core + SQLite; enums stored as strings; unique index on (ClaimantId, SubmissionKey) for idempotency; `Version` as concurrency token.
**Learned:** EF treats a new child with a code-assigned Guid as an existing row (UPDATE instead of INSERT) → `ValueGeneratedNever()`.
**Shortcut:** `EnsureCreated` instead of migrations – production would run EF migrations in the pipeline. (Hit this later: adding outbox tables required deleting `claims.db`.)

## Step 4b – Read API
**Accepted:** DTOs separate from entities; ProblemDetails for all errors (422 rule / 409 conflict / 404 / 500); clamped paging; `AsNoTracking` for reads; OpenAPI as the frontend contract.
**Adapted:** the .NET 9+ template no longer ships Swagger UI → added the SwaggerUI package on top of the built-in OpenAPI document.
**Caught by running it:** Swagger showed enums as `integer` while the API returned strings – contract/implementation mismatch. Cause (diagnosed with AI): the built-in OpenAPI generator reads the HTTP JSON options, not MVC's `AddJsonOptions`. Fixed with `ConfigureHttpJsonOptions`. Why it matters: frontend types generated from the contract would have been wrong.
**Caught by running it:** dates from SQLite came back without `Z` (Kind = Unspecified) → a browser in UTC+8 would show times 8 h off. Fixed with a UTC value converter via `ConfigureConventions`.

## Step 5a – Authentication and data scoping
**Accepted:** JWT with `role` and `market` claims; scoping in the query (`VisibleTo`): claimant → own claims, handler → own market, manager → all; 404 (not 403) for claims you can't see; reserve and internal notes hidden server-side for claimants.
**Accepted:** user reloaded from the DB per request so a changed authority limit applies immediately; same error for unknown email and wrong password.
**Verified:** PowerShell calls as Aisyah (only her 4 claims, reserve hidden) and Jason (only SG, reserve visible).
**Shortcut:** local passwords and signing key in config → production: Entra ID / External ID + Key Vault.

## Step 5b – Commands
**Decision:** commands are synchronous REST because the user needs an immediate answer (validation, "already assigned", authority limit).
**Accepted:** thin controllers (load → domain method → save → return fresh state); `allowedActions` returned to drive the UI (a hint – the domain still re-checks).
**Verified:** Raj approving 25,000 → 422 authority limit; manager approves → OK; full timeline recorded.
**Debugged:** submit returned 400 → inspected the inputs → `$pol` was empty. Windows PowerShell 5.1 passes a JSON array as one object through the pipeline; wrapping the call in `()` unrolls it. The bug was in my test script, not the API.
**Fixed (my mistake):** build errors from records not saved / an extra `)` in the mapper. Turned on Auto Save.

## Step 6a – Transactional outbox + events
**Decision:** REST for commands, events for facts that other parts of the business react to (fan-out; must not slow down or break the user's action).
**Accepted:** transactional outbox to avoid the dual-write problem (DB commit + broker publish are not atomic); background publisher; at-least-once delivery; idempotent consumer via `ProcessedEvents` (EventId + consumer).
**Accepted:** transport behind `IEventPublisher`; in-memory bus for zero-setup runs and tests.
**Verified:** notification appears ~0.5 s after the API response; one event notifies claimant and handler; internal ReserveChanged notifies nobody.

## Step 6b – Kafka
**Accepted:** Kafka (KRaft via docker compose) behind the same interface; config switch InMemory/Kafka; key = ClaimId → per-claim ordering.
**Verified in Kafka UI:** all events of one claim on the same partition, in order; payload with type, schemaVersion, currency.
**Accepted:** producer `acks=all` + idempotence; consumer manual commit after handling + DLQ after 3 attempts.
**Observed:** with Kafka not yet running, the API stayed up and the client kept retrying.
<!-- TODO: after you run the test (docker stop claims-kafka → submit a claim → docker start claims-kafka → notification arrives), add:
**Verified:** with Kafka stopped, a submitted claim saved normally; the event waited in the outbox and was delivered when Kafka restarted. -->
**Fixed (my mistakes):** `docker-compose.yml` and `.gitignore` ended up inside `docs/` (git then showed 600+ build files as changes); `appsetting.Kafka.json` typo meant the Kafka config was silently not loaded.

## Step 7 – Dashboards
**Decision:** exposure = sum of reserves on open claims, reported per currency (no FX source → no fake regional total).
**Decision:** workload = unassigned, SLA breaches (> 2 days), ageing, per-handler load and decision speed.
**Verified:** MYR 31,800 = 4,800 + 15,000 + 12,000 (open MY claims), SGD 7,500, THB 45,000; Raj sees MYR only; claimant gets 403.
**Shortcut:** computed on read, sums in memory (SQLite can't aggregate decimals) → at scale: read model from the Kafka events (CQRS).

## Step 8 – Integration tests
**Result:** 21/21 green in ~9 s (domain + API).
**Accepted:** `WebApplicationFactory`, temp SQLite per run, in-memory bus (no Docker needed for tests); race test with `Task.WhenAll`; async notification asserted by polling (eventual consistency), not fixed sleeps.
**Fixed:** EF warned about a single query with two collection includes (cartesian explosion) → `AsSplitQuery`.
**Fixed:** build failed with "file locked by Claims.Api" → stop the running API before building on Windows.

## Step 9a – Angular foundation
**Adapted to my version:** Angular CLI 22 → zoneless + OnPush by default, `@Service()`, no `.component` suffix. Async data held in signals so the view updates.
**Decision:** one app, two lazy route areas (`/claimant`, `/staff`) behind `canMatch` role guards → claimants never download staff code (confirmed in the build output: separate lazy chunks).
**Accepted:** dev proxy for `/api` (no CORS); JWT added by an HTTP interceptor; 401 → logout; one `errorMessage()` helper because the backend returns one error shape.
**Caught at compile time:** component class `ClaimDetail` clashed with the `ClaimDetail` model type → component renamed to `ClaimPage`.
**Shortcuts:** hand-written TS models (→ generate from OpenAPI); token in sessionStorage (→ MSAL / Entra in production).

## Step 9b – Claimant pages
**Decision:** one shared `ClaimPage` for both audiences; buttons come from server `allowedActions`, staff-only fields arrive null → the UI has no business rules.
**Accepted:** reactive form; claim type derived from the chosen policy; max date = today (mirrors the domain rule); idempotency key generated once per form.

## Step 10 – Staff pages
**Decision:** staff reuse `ClaimPage`; queue defaults to Unassigned, oldest first, SLA breaches in red; manager-only market filter (backend enforces scoping); dashboard loads workload + exposure in parallel.
**Caught by looking at the UI:** "MYR60,000.00" (Angular currency pipe, no space) → `MoneyPipe` ("MYR 60,000.00", currency mandatory); timeline date glued to the action (Angular strips whitespace between tags) → CSS margin.
**Tested live:** Raj vs Mei Ling pick-up race in two browsers → Mei Ling got 422 "already assigned to Raj Kumar".
**Overrode:** her page stayed stale (only 409 triggered a reload) → reload on 409 or 422.

## Step 11 – Docs and submission
**Verified:** clean clone from GitHub → `dotnet test` 21/21, API and frontend start following only the README.
**Fixed (my mistake):** README first landed in `frontend/` and was missing from the repo root; caught by checking the GitHub page and by the clean-clone test.
