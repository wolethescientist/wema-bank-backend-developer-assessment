# Wema Bank – Customer Onboarding API

[![CI](https://github.com/wolethescientist/wema-bank-backend-developer-assessment/actions/workflows/ci.yml/badge.svg)](https://github.com/wolethescientist/wema-bank-backend-developer-assessment/actions/workflows/ci.yml)

An ASP.NET Core microservice for **customer onboarding with phone-number OTP verification**, **retrieval of onboarded customers**, and **the bank list from the ALAT tech-test API**. It uses Microsoft SQL Server via Entity Framework Core and documents every endpoint with Swagger/OpenAPI.

- [Quick start (Docker, one command)](#quick-start-docker)
- [Endpoints](#endpoints)
- [Walkthrough](#walkthrough-onboard-a-customer)
- [Prerequisites](#prerequisites) · [Running without Docker](#running-the-api-without-docker) · [Configuration](#configuration) · [Database and migrations](#database-and-migrations) · [Tests](#running-the-tests)
- [Architecture](#architecture) · [Design decisions](#design-decisions) · [Assumptions](#assumptions)

---

## Quick start (Docker)

Requires Docker Desktop (or Docker Engine with Compose v2).

```bash
cp .env.example .env
# edit .env and set MSSQL_SA_PASSWORD, e.g. Local_Dev_Passw0rd! (8+ chars, upper, lower, digit, symbol; no ';')
docker compose up --build
```

Then open **http://localhost:8080/swagger**.

Compose starts SQL Server 2022 and the API. On start-up the API waits for the database, applies the EF Core migrations (creating the schema and seeding the 36 states, the FCT and 774 LGAs), and runs in the `Development` environment. That environment shows Swagger and returns the OTP in the onboarding response, so you can test the whole flow without an SMS provider.

> **Apple Silicon:** SQL Server publishes x64 images only. Docker Desktop runs them under emulation, which is already configured (`platform: linux/amd64`). The first start takes about 15–30 s.

To stop: `docker compose down` (add `-v` to delete the database volume).

**Troubleshooting**
- `all predefined address pools have been fully subnetted`: Docker has run out of network ranges because of old, unused networks. Run `docker network prune`, which only removes networks that no container is using.
- Port 1433 or 8080 already in use: set `SQL_PORT` / `API_PORT` in `.env`.
- The `api` container exits at start-up: check `docker compose logs api`. A wrong `MSSQL_SA_PASSWORD`, or one containing `;`, is the usual cause.

---

## Endpoints

All routes are versioned under `/api/v1`. Errors are [RFC 9457 problem details](#error-format).

| Method | Route | Purpose |
|---|---|---|
| `POST` | `/api/v1/customers/onboarding` | **Step 1:** validate the details, save the customer as `PendingVerification`, send an OTP. Returns **202**. |
| `POST` | `/api/v1/customers/onboarding/verify-otp` | **Step 2:** verify the OTP. The customer becomes `Onboarded`. Returns **200** with the customer. |
| `POST` | `/api/v1/customers/onboarding/resend-otp` | Send a new OTP for a pending onboarding (60 s cooldown). |
| `GET` | `/api/v1/customers?page=1&pageSize=20` | **All onboarded customers**, newest first, paginated (max 100 per page). |
| `GET` | `/api/v1/customers/{id}` | One onboarded customer. |
| `GET` | `/api/v1/states` | All 36 states and the FCT (for the `stateId` dropdown). |
| `GET` | `/api/v1/states/{stateId}/lgas` | LGAs in a state (for the `lgaId` dropdown). |
| `GET` | `/api/v1/banks` | Banks from the ALAT **GetBanks** endpoint (cached). |
| `GET` | `/health/live`, `/health/ready` | Liveness, and readiness including a database check. |

## Walkthrough: onboard a customer

You can do this in Swagger, or with curl:

```bash
# 1. Pick a state and an LGA (Lagos = 25, Ikeja = 516)
curl http://localhost:8080/api/v1/states
curl http://localhost:8080/api/v1/states/25/lgas

# 2. Start onboarding
curl -X POST http://localhost:8080/api/v1/customers/onboarding \
  -H "Content-Type: application/json" \
  -d '{"phoneNumber":"08031234567","email":"ada@example.com","password":"Str0ng!Passw0rd","stateId":25,"lgaId":516}'
# 202 -> {"customerId":"…","phoneNumber":"+234803****567","status":"PendingVerification",
#         "otpExpiresAt":"…","resendAvailableAt":"…","developmentOtp":"482913"}

# 3. Verify the OTP (from "developmentOtp", or from the API log line "[MOCK SMS] …")
curl -X POST http://localhost:8080/api/v1/customers/onboarding/verify-otp \
  -H "Content-Type: application/json" \
  -d '{"phoneNumber":"08031234567","otp":"482913"}'
# 200 -> the customer, status "Onboarded"

# 4. The customer now appears in the list
curl "http://localhost:8080/api/v1/customers?page=1&pageSize=20"

# Banks from the ALAT API
curl http://localhost:8080/api/v1/banks
```

Things to try:
- `stateId: 1` (Abia) with `lgaId: 516` (Ikeja) returns **400** `location.lga_not_in_state`.
- Onboarding the same phone again after verification returns **409**.
- A wrong OTP returns **400** `otp.invalid` with the attempts remaining. Five wrong attempts lock the OTP.
- `resend-otp` within 60 s returns **429** with a `Retry-After` header.

---

## Prerequisites

| Tool | Version | Needed for |
|---|---|---|
| [.NET SDK](https://dotnet.microsoft.com/download/dotnet/10.0) | **10.0** (LTS) or newer | building, running, tests |
| [Docker](https://www.docker.com/products/docker-desktop/) | any recent | SQL Server, the compose setup, integration tests |
| SQL Server | 2019+ | only if you'd rather use your own instance than Docker |

`global.json` pins the .NET 10 SDK and rolls forward to newer SDKs.

## Running the API without Docker

You can run the API with `dotnet run` against SQL Server in Docker (or your own instance).

```bash
# 1. Start only SQL Server (uses MSSQL_SA_PASSWORD from .env)
docker compose up -d sqlserver

# 2. Store the connection string in user-secrets (kept outside the repository)
dotnet user-secrets --project src/Wema.Onboarding.Api set "ConnectionStrings:OnboardingDb" \
  "Server=localhost,1433;Database=WemaOnboarding;User Id=sa;Password=<your MSSQL_SA_PASSWORD>;TrustServerCertificate=true"

# 3. Run (Development profile: Swagger, auto-migrations, OTP echoed in responses)
dotnet run --project src/Wema.Onboarding.Api --launch-profile http
```

Swagger: **http://localhost:5080/swagger**

## Configuration

Settings come from `appsettings.json`, then `appsettings.{Environment}.json`, then user-secrets (Development), then environment variables. Later sources win. Environment variables use `__` for nesting, e.g. `ConnectionStrings__OnboardingDb`. **No secrets are committed**; `.env` is git-ignored.

| Setting | Default | Notes |
|---|---|---|
| `ConnectionStrings:OnboardingDb` | — | **Required.** SQL Server connection string. |
| `Database:ApplyMigrationsOnStartup` | `false` (`true` in Development) | Applies EF migrations at start-up. |
| `Swagger:Enabled` | `false` (`true` in Development) | Serves Swagger UI at `/swagger`. |
| `Otp:Length` / `Lifetime` / `MaxAttempts` / `ResendCooldown` | `6` / `00:05:00` / `5` / `00:01:00` | OTP policy. |
| `Otp:HashingKey` | — | HMAC key for stored OTP hashes, at least 32 chars. **Required outside Development**; in Development a random per-process key is used if it's empty. |
| `Otp:ExposeOtpInResponse` | `false` (`true` in Development) | Returns the OTP in responses for testing. **Startup fails if it's enabled outside Development.** |
| `Onboarding:PendingRegistrationTtl` | `1.00:00:00` | After this long, an unverified registration stops reserving its email address. |
| `AlatApi:BaseUrl` | `https://wema-alatdev-apimgt.azure-api.net/alat-test/` | ALAT tech-test API gateway. |
| `AlatApi:SubscriptionKey` | — | Optional `Ocp-Apim-Subscription-Key` (see [Assumptions](#assumptions)). |
| `BankDirectory:CacheDuration` | `01:00:00` | How long the bank list is cached. |
| `RateLimiting:OtpPermitLimit` / `OtpWindow` / `GlobalPermitsPerMinute` | `10` / `00:01:00` / `300` | Per-IP rate limits. |

All options are validated at start-up, so a bad configuration fails immediately with a clear message rather than on the first request.

## Database and migrations

The schema is managed with **EF Core migrations** in `src/Wema.Onboarding.Infrastructure/Persistence/Migrations`. The initial migration creates the tables and seeds the reference data.

| Table | Purpose |
|---|---|
| `States` | 36 states and the FCT (stable IDs) |
| `Lgas` | 774 LGAs, each linked to a state |
| `Customers` | Customers: unique phone and email, status, PBKDF2 password hash, `rowversion` |
| `OtpChallenges` | Issued OTPs: HMAC hash only, expiry, attempts, status, `rowversion` |

**Automatic:** in Development (and in Docker Compose) migrations run at start-up.

**Manual** (e.g. when `Database:ApplyMigrationsOnStartup` is `false`):

```bash
dotnet tool restore   # installs the pinned dotnet-ef from dotnet-tools.json

dotnet ef database update \
  --project src/Wema.Onboarding.Infrastructure \
  --startup-project src/Wema.Onboarding.Api \
  --connection "Server=localhost,1433;Database=WemaOnboarding;User Id=sa;Password=<password>;TrustServerCertificate=true"

# Or generate an idempotent SQL script for a DBA-run deployment:
dotnet ef migrations script --idempotent --output migrate.sql \
  --project src/Wema.Onboarding.Infrastructure --startup-project src/Wema.Onboarding.Api
```

## Running the tests

```bash
# Unit tests: fast, no external dependencies (134 tests)
dotnet test --project tests/Wema.Onboarding.UnitTests

# Integration tests: need Docker running; start a throwaway SQL Server via Testcontainers
dotnet test --project tests/Wema.Onboarding.IntegrationTests

# Everything, with code coverage
dotnet test --coverage
```

The tests use **xUnit v3** on Microsoft.Testing.Platform (configured in `global.json`), with NSubstitute and Shouldly.

- **Unit tests** cover the business rules:
  - The LGA must belong to the selected state.
  - The OTP must be verified before onboarding counts as complete. This includes expiry, lock-out after too many attempts, single use, resend cooldown and superseded codes.
  - Duplicate phone and email numbers are rejected, and abandoned registrations are handled.
  - Concurrency conflicts are handled.
  - Phone-number normalisation and all validators.
  - Caching: one upstream call, stampede protection, failures not cached.
  - The ALAT client against the real payload shape.
  - Cryptography: HMAC OTP hashes, the CSPRNG generator and PBKDF2 passwords.
  - Integrity of the 774-LGA seed data.
- **Integration tests** host the real API in memory against a real SQL Server. They cover the full onboarding flow end to end, error responses, health checks, and the two constraints the database enforces itself: the composite foreign key that keeps an LGA inside its state, and unique phone numbers.

GitHub Actions ([`ci.yml`](.github/workflows/ci.yml)) runs on every push:
- builds with warnings treated as errors;
- runs both test suites;
- checks that the EF model has no unmigrated changes;
- builds the Docker image.

---

## Architecture

```
src/
  Wema.Onboarding.Domain          Entities + business invariants (no dependencies)
  Wema.Onboarding.Application     Use cases, DTOs, validators, Result pattern, ports (interfaces)
  Wema.Onboarding.Infrastructure  EF Core/SQL Server, repositories, crypto, mock SMS, ALAT HTTP client
  Wema.Onboarding.Api             Controllers, Swagger, problem details, rate limiting, health checks
tests/
  Wema.Onboarding.UnitTests
  Wema.Onboarding.IntegrationTests
```

This is a clean-architecture layout: dependencies point inwards, and `Domain` and `Application` know nothing about EF Core, HTTP or SQL Server.

**Patterns used, and why:**

| Pattern | Where | Why |
|---|---|---|
| Repository + Unit of Work | `ICustomerRepository`, `IOtpChallengeRepository`, `IUnitOfWork` (the `DbContext`) | Keeps EF out of the use cases, makes them unit-testable, and commits one atomic transaction per request. |
| Result pattern | `Result<T>` / `Error` | Expected failures (validation, conflicts) are values, not exceptions. Each error carries a type that maps to an HTTP status, plus a stable `code`. |
| Strategy | `IOtpSender` → `LoggingOtpSender` | The mock SMS sender can be swapped for a real provider by changing one registration. |
| Options pattern | `OtpOptions`, `AlatApiOptions`, … | Strongly typed configuration, validated at start-up. |
| Typed HttpClient + resilience pipeline | `AlatBankDirectoryClient` | Pooled connections (no socket exhaustion), with retries, timeouts and a circuit breaker. |
| Cache-aside | `BankService`, `LocationService` via `HybridCache` | Avoids repeated slow upstream calls and database reads. |
| CQRS-lite | `CustomerOnboardingService` (writes) / `CustomerQueryService` (reads) | Writes load tracked aggregates; reads project straight to DTOs without change tracking. |
| Rich domain model | `Customer`, `OtpChallenge` | State changes go through methods that enforce invariants, e.g. an OTP is single-use and locks after too many attempts. |

## Design decisions

### Onboarding and OTP
- **Two steps.** The brief says the OTP must be verified *before onboarding is considered successful*. So step 1 stores the customer as `PendingVerification`, and only step 2 (a correct OTP) sets `Onboarded`. The "onboarded customers" endpoint returns only `Onboarded` customers.
- **OTP security:**
  - Codes come from the OS CSPRNG (`RandomNumberGenerator`).
  - Only an **HMAC-SHA256 hash keyed with a server secret** is stored. A plain hash of a 6-digit code could be reversed instantly, because there are only a million possible codes.
  - Codes are compared in constant time.
  - A code expires after 5 minutes, is single-use, and locks after 5 wrong attempts.
  - Issuing a new code invalidates the previous one.
  - Resends have a 60 s cooldown, and the OTP endpoints are rate-limited per IP, which caps both SMS cost and guessing.
- **Race safety.** `rowversion` concurrency tokens stop parallel guesses from slipping past the attempt limit. Unique indexes turn a concurrent duplicate registration into a clean **409** instead of a 500.
- **Mocked SMS.** As the brief allows, `LoggingOtpSender` writes the message to the log: `[MOCK SMS] To +234803****567: Your Wema Bank onboarding code is …`.

### LGA must belong to the state
- The rule is checked against an in-memory catalog of states and LGAs: frozen dictionaries, loaded from the database once and cached. Validation therefore needs no database round trip, and the client gets a precise message, e.g. `'Ikeja' is not an LGA in Abia State.`
- **The database enforces it as well.** `Customers` has a composite foreign key `(LgaId, StateId) → Lgas(Id, StateId)`, so an inconsistent row cannot be stored even by a bug or a manual insert. An integration test proves this.

### Banks (ALAT GetBanks)
- `GET https://wema-alatdev-apimgt.azure-api.net/alat-test/api/Shared/GetAllBanks` is called through a typed `HttpClient` with the standard resilience handler (retry with jitter, 10 s per-attempt and 30 s total timeouts, circuit breaker).
- The response is deserialised straight from the network stream with source-generated `System.Text.Json`, without buffering the body as a string, and mapped to our own `BankResponse`, so upstream changes don't leak to our clients.
- The list is cached for 1 hour with `HybridCache`. The upstream call takes about 1 s, while a cached response is served in milliseconds. Concurrent cache misses share **one** upstream call, and failures are never cached.
- If the ALAT API is down and nothing is cached, the endpoint returns **503** problem details.

### Efficiency and memory
- **Database:**
  - Contexts are pooled (`AddDbContextPool`).
  - Read queries use `AsNoTracking` and project directly into DTOs, so only the needed columns are read and no entities are tracked.
  - Indexes back every lookup: phone, email, (customer, created) for the latest OTP, and (status, onboarded-at) for the customer list.
  - IDs are sequential GUIDs, so the clustered index doesn't fragment.
  - The customer list is **paginated** (max 100), which keeps response size and memory bounded however many customers there are.
- **Caching:**
  - Cached objects are immutable and marked `[ImmutableObject(true)]`, so `HybridCache` returns the **same instance** on every hit instead of a copy. A unit test asserts this.
  - Static reference data (states and LGAs) is cached for 24 h, and `Cache-Control` headers let clients and proxies cache it too.
- **Code:**
  - Logging uses source-generated `[LoggerMessage]` methods, which avoid boxing and string formatting when a level is disabled.
  - Phone parsing works on stack-allocated spans.
- **Hosting:**
  - Request bodies are capped at 64 KB.
  - The container uses a **chiseled** (distroless) .NET image: small, non-root, with no shell.

### API conventions
- Errors use RFC 9457 problem details, with a stable `code` (e.g. `otp.expired`), a `traceId` and per-field `errors` for validation.
- Every endpoint accepts a `CancellationToken`.
- Responses use proper status codes: 202 when an OTP is sent, 409 for conflicts, and 429 with `Retry-After`.
- Enums are serialised as strings.
- Swagger is generated from XML comments, with examples.
- A global exception handler never leaks stack traces.

### Error format

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.1",
  "title": "One or more validation errors occurred.",
  "status": 400,
  "detail": "'Ikeja' is not an LGA in Abia State.",
  "instance": "POST /api/v1/customers/onboarding",
  "errors": { "lgaId": ["'Ikeja' is not an LGA in Abia State."] },
  "code": "location.lga_not_in_state",
  "traceId": "00-4f1c…-01"
}
```

## Assumptions

1. **Nigerian mobile numbers only.** Accepted formats are `080…`, `234…` and `+234…`, with spaces and dashes ignored. Numbers are stored in E.164 (`+2348031234567`). Valid prefixes are 070, 080, 081, 090 and 091.
2. **The phone number is the only thing verified.** The brief only requires phone OTP verification. The email is checked for format and uniqueness but not verified by email.
3. **The phone number identifies an onboarding.** `verify-otp` and `resend-otp` take the phone number plus the code. Re-submitting step 1 with the same unverified phone replaces the pending details and sends a new OTP. This stops an abandoned attempt from locking the number forever.
4. **Abandoned registrations release their email after 24 h** (configurable). Before that, using the same email with another phone number returns `409 customer.email_pending_verification`.
5. **"Returns all customers" is paginated**, defaulting to 20 per page with a maximum of 100. An unbounded list would grow without limit and become a memory and latency problem. The response includes `totalCount` and `totalPages`.
6. **States and LGAs are identified by ID.** Clients get them from `/api/v1/states` and `/api/v1/states/{id}/lgas`. The data covers 36 states plus the FCT and 774 LGAs. It comes from [xosasx/nigerian-local-government-areas](https://github.com/xosasx/nigerian-local-government-areas) (MIT licence), was cross-checked against the official per-state LGA counts, and corrects one name: FCT "Abuja" → "Abuja Municipal".
7. **Password policy.** 8–128 characters with at least one uppercase letter, lowercase letter, digit and symbol. Passwords are stored as ASP.NET Core Identity PBKDF2 hashes (HMAC-SHA512, 100,000 iterations), and are never returned or logged.
8. **ALAT API behaviour.** These points were observed on 11 Dec 2026:
   - The portal marks the API as subscription-required (`Ocp-Apim-Subscription-Key`), but the live endpoint answers without a key. The key is therefore optional configuration and is sent only when set.
   - The portal documents `result` as a single object, but the live API returns an **array** and includes an undocumented `bankLogo` field. The client follows the live behaviour.
   - Entries with no name or code are skipped.
   - Duplicates from upstream (e.g. two entries with code `035`, "ALATbyWEMA" and "WEMA BANK") are passed through unchanged.
9. **No authentication on these endpoints.** The brief doesn't mention auth. In production this service would sit behind the bank's API gateway or identity provider, and the customer list would need an authorised staff role.
10. **The OTP is echoed only in Development.** `developmentOtp` exists purely so reviewers can test without an SMS provider. Startup fails if `Otp:ExposeOtpInResponse` is enabled in any other environment.
11. **Rate limits are per client IP.** Behind a reverse proxy, forwarded headers would need configuring so the real client IP is used.

## Production next steps

This was out of scope for the assessment, but would come next:
- a real SMS provider behind `IOtpSender`, ideally sent through an outbox for guaranteed delivery;
- authentication and authorisation;
- OpenTelemetry traces and metrics;
- a distributed L2 cache (Redis) for `HybridCache` when running several instances;
- migrations run as a deployment step rather than at start-up;
- secrets in Azure Key Vault.
