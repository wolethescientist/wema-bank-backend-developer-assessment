# Wema Bank customer onboarding API

[![CI](https://github.com/wolethescientist/wema-bank-backend-developer-assessment/actions/workflows/ci.yml/badge.svg)](https://github.com/wolethescientist/wema-bank-backend-developer-assessment/actions/workflows/ci.yml)

An ASP.NET Core service that onboards customers with OTP verification of their phone number, lists the customers who have finished onboarding, and returns the bank list from the ALAT tech-test API. Data lives in SQL Server through Entity Framework Core, and every endpoint is documented in Swagger.

Contents: [quick start](#quick-start-with-docker) · [endpoints](#endpoints) · [walkthrough](#walkthrough-onboard-a-customer) · [prerequisites](#prerequisites) · [running without Docker](#running-the-api-without-docker) · [configuration](#configuration) · [database and migrations](#database-and-migrations) · [tests](#running-the-tests) · [architecture](#architecture) · [design decisions](#design-decisions) · [assumptions](#assumptions)

## Quick start with Docker

You need Docker Desktop, or Docker Engine with Compose v2.

```bash
cp .env.example .env
# edit .env and set MSSQL_SA_PASSWORD, e.g. Local_Dev_Passw0rd! (8+ chars, upper, lower, digit, symbol; no ';')
docker compose up --build
```

Then open http://localhost:8080/swagger.

Compose starts SQL Server 2022 and the API. The API waits for the database, applies the EF Core migrations (which create the schema and seed the 36 states, the FCT and 774 LGAs) and runs in the `Development` environment. In that environment Swagger is on and the onboarding response includes the OTP, so you can test the whole flow without an SMS provider.

The first build downloads the .NET SDK and runtime images and every NuGet package, so it can take a few minutes on a slow connection. After that, a rebuild after a code change takes under 10 seconds.

SQL Server only publishes x64 images. On Apple Silicon, Docker Desktop runs it under emulation (`platform: linux/amd64` is already set), and the database takes 15 to 30 seconds to start.

To stop everything, run `docker compose down`. Add `-v` to delete the database volume as well.

If something goes wrong:
- `all predefined address pools have been fully subnetted` means Docker has run out of network ranges because of old networks from other projects. `docker network prune` removes the networks no container is using.
- If port 1433 or 8080 is taken, set `SQL_PORT` or `API_PORT` in `.env`.
- If the `api` container exits at start-up, check `docker compose logs api`. The usual cause is a wrong `MSSQL_SA_PASSWORD`, or one that contains `;`.

## Endpoints

All routes are under `/api/v1`. Errors use the [RFC 9457 problem details format](#error-format).

| Method | Route | What it does |
|---|---|---|
| `POST` | `/api/v1/customers/onboarding` | Step 1. Validates the details, saves the customer as `PendingVerification` and sends an OTP. Returns 202. |
| `POST` | `/api/v1/customers/onboarding/verify-otp` | Step 2. Checks the OTP and the verification token from step 1, and marks the customer `Onboarded`. Returns 200 with the customer. |
| `POST` | `/api/v1/customers/onboarding/resend-otp` | Sends a new OTP and a new verification token for a pending onboarding, at most once every 60 seconds. |
| `GET` | `/api/v1/customers?page=1&pageSize=20` | All onboarded customers, newest first, 100 per page at most. |
| `GET` | `/api/v1/customers/{id}` | One onboarded customer. |
| `GET` | `/api/v1/states` | The 36 states and the FCT, for picking a `stateId`. |
| `GET` | `/api/v1/states/{stateId}/lgas` | The LGAs in a state, for picking an `lgaId`. |
| `GET` | `/api/v1/banks` | Banks from the ALAT GetBanks endpoint, cached. |
| `GET` | `/health/live`, `/health/ready` | Liveness, and readiness including a database check. |

## Walkthrough: onboard a customer

Use Swagger, or curl:

```bash
# 1. Pick a state and an LGA (Lagos = 25, Ikeja = 516)
curl http://localhost:8080/api/v1/states
curl http://localhost:8080/api/v1/states/25/lgas

# 2. Start onboarding
curl -X POST http://localhost:8080/api/v1/customers/onboarding \
  -H "Content-Type: application/json" \
  -d '{"phoneNumber":"08031234567","email":"ada@example.com","password":"Str0ng!Passw0rd","stateId":25,"lgaId":516}'
# 202 -> {"customerId":"…","verificationToken":"mhhmZwZJi4N-…","phoneNumber":"+234803****567",
#         "status":"PendingVerification","otpExpiresAt":"…","resendAvailableAt":"…","developmentOtp":"482913"}

# 3. Verify the OTP (from "developmentOtp", or from the API log line "[MOCK SMS] …"),
#    sending back the verificationToken from step 2
curl -X POST http://localhost:8080/api/v1/customers/onboarding/verify-otp \
  -H "Content-Type: application/json" \
  -d '{"phoneNumber":"08031234567","verificationToken":"<verificationToken>","otp":"482913"}'
# 200 -> the customer, status "Onboarded"

# 4. The customer now appears in the list
curl "http://localhost:8080/api/v1/customers?page=1&pageSize=20"

# Banks from the ALAT API
curl http://localhost:8080/api/v1/banks
```

Some error cases to try:
- `stateId: 1` (Abia) with `lgaId: 516` (Ikeja) returns 400 `location.lga_not_in_state`.
- Onboarding a phone number that is already verified returns 409.
- A wrong OTP returns 400 `otp.invalid` with the number of attempts left. After five wrong attempts the OTP is locked.
- Calling `resend-otp` again within 60 seconds returns 429 with a `Retry-After` header.
- Verifying with the right OTP but a different or older `verificationToken` returns 400 `otp.verification_token_mismatch`.

## Prerequisites

| Tool | Version | Needed for |
|---|---|---|
| [.NET SDK](https://dotnet.microsoft.com/download/dotnet/10.0) | 10.0 (LTS) | building, running and testing |
| [Docker](https://www.docker.com/products/docker-desktop/) | any recent version | SQL Server, the compose setup and the integration tests |
| SQL Server | 2019 or later | only if you use your own instance instead of Docker |

A newer SDK such as .NET 11 can build the code, but running the API and the tests needs the .NET 10 runtime, which comes with the .NET 10 SDK. On macOS: `brew install --cask dotnet-sdk@10`.

## Running the API without Docker

You can run the API with `dotnet run` against SQL Server in Docker or your own instance.

```bash
# 1. Start only SQL Server (uses MSSQL_SA_PASSWORD from .env)
docker compose up -d sqlserver

# 2. Store the connection string in user-secrets, which live outside the repository
dotnet user-secrets --project src/Wema.Onboarding.Api set "ConnectionStrings:OnboardingDb" \
  "Server=localhost,1433;Database=WemaOnboarding;User Id=sa;Password=<your MSSQL_SA_PASSWORD>;TrustServerCertificate=true"

# 3. Run (Development profile: Swagger, automatic migrations, OTP included in responses)
dotnet run --project src/Wema.Onboarding.Api --launch-profile http
```

Swagger is then at http://localhost:5080/swagger.

## Configuration

Settings are read from `appsettings.json`, then `appsettings.{Environment}.json`, then user-secrets (Development only), then environment variables, and later sources win. Environment variables use `__` for nesting, e.g. `ConnectionStrings__OnboardingDb`. The repository contains no secrets, and `.env` is git-ignored.

| Setting | Default | Notes |
|---|---|---|
| `ConnectionStrings:OnboardingDb` | none | Required. The SQL Server connection string. |
| `Database:ApplyMigrationsOnStartup` | `false` (`true` in Development) | Applies EF migrations at start-up. |
| `Swagger:Enabled` | `false` (`true` in Development) | Serves Swagger UI at `/swagger`. |
| `Otp:Length` / `Lifetime` / `MaxAttempts` / `ResendCooldown` | `6` / `00:05:00` / `5` / `00:01:00` | The OTP policy. |
| `Otp:HashingKey` | none | Secret used to hash stored OTPs, at least 32 characters. Required outside Development. In Development an empty key is replaced by a random one for each run. |
| `Otp:ExposeOtpInResponse` | `false` (`true` in Development) | Includes the OTP in responses for testing. The app refuses to start if this is on outside Development. |
| `Onboarding:PendingRegistrationTtl` | `1.00:00:00` | How long an unverified registration keeps its email address reserved. |
| `AlatApi:BaseUrl` | `https://wema-alatdev-apimgt.azure-api.net/alat-test/` | The ALAT tech-test API gateway. |
| `AlatApi:SubscriptionKey` | none | Optional `Ocp-Apim-Subscription-Key` (see [assumptions](#assumptions)). |
| `BankDirectory:CacheDuration` | `01:00:00` | How long the bank list is cached. |
| `RateLimiting:OtpPermitLimit` / `OtpWindow` / `GlobalPermitsPerMinute` | `10` / `00:01:00` / `300` | Rate limits per client IP. |

Every option is validated at start-up, so a bad value stops the app with a clear message instead of failing on the first request.

## Database and migrations

The schema is managed with EF Core migrations in `src/Wema.Onboarding.Infrastructure/Persistence/Migrations`. The initial migration creates the tables and seeds the reference data.

| Table | Contents |
|---|---|
| `States` | The 36 states and the FCT, with fixed IDs |
| `Lgas` | The 774 LGAs, each linked to a state |
| `Customers` | Customers, with unique phone and email, status, PBKDF2 password hash and `rowversion` |
| `OtpChallenges` | Issued OTPs: a keyed hash of the code, expiry, attempts, status and `rowversion` |

In Development and in Docker Compose, migrations run automatically at start-up. When `Database:ApplyMigrationsOnStartup` is `false`, apply them by hand:

```bash
dotnet tool restore   # installs the pinned dotnet-ef from dotnet-tools.json

dotnet ef database update \
  --project src/Wema.Onboarding.Infrastructure \
  --startup-project src/Wema.Onboarding.Api \
  --connection "Server=localhost,1433;Database=WemaOnboarding;User Id=sa;Password=<password>;TrustServerCertificate=true"

# Or generate an idempotent SQL script for a DBA to run:
dotnet ef migrations script --idempotent --output migrate.sql \
  --project src/Wema.Onboarding.Infrastructure --startup-project src/Wema.Onboarding.Api
```

## Running the tests

```bash
# Unit tests: no external dependencies, run in under a second (141 tests)
dotnet test --project tests/Wema.Onboarding.UnitTests

# Integration tests: need Docker running; Testcontainers starts a throwaway SQL Server (13 tests)
dotnet test --project tests/Wema.Onboarding.IntegrationTests

# Everything, with code coverage
dotnet test --coverage
```

The tests use xUnit v3 on Microsoft.Testing.Platform (set in `global.json`), with NSubstitute and Shouldly.

The unit tests cover the business rules:
- the LGA must belong to the selected state;
- onboarding only completes after the OTP is verified, including expiry, lock-out after too many attempts, single use, the resend cooldown and replaced codes;
- duplicate phone numbers and emails are rejected, and abandoned registrations are cleaned up;
- concurrency conflicts;
- phone number parsing and every validator;
- caching: one upstream call for many requests, and failures that are not cached;
- the ALAT client against the real response shape;
- OTP hashing, OTP generation and password hashing;
- the 774-LGA seed data.

The integration tests run the real API in memory against a real SQL Server. They go through the whole onboarding flow and the error responses, check the health endpoints, and confirm that the database itself rejects an LGA from the wrong state and a duplicate phone number.

GitHub Actions ([`ci.yml`](.github/workflows/ci.yml)) runs on every push. It builds with warnings treated as errors, runs both test suites, checks that the EF model has no changes missing a migration, and builds the Docker image.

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

The layout follows clean architecture. Dependencies point inwards, and `Domain` and `Application` know nothing about EF Core, HTTP or SQL Server.

| Pattern | Where | Why |
|---|---|---|
| Repository and unit of work | `ICustomerRepository`, `IOtpChallengeRepository`, `IUnitOfWork` (the `DbContext`) | Keeps EF out of the use cases so they can be unit tested, and saves each request in one transaction. |
| Result pattern | `Result<T>` and `Error` | Expected failures such as validation errors and conflicts are returned as values instead of thrown. Each error has a type that maps to an HTTP status and a stable `code`. |
| Strategy | `IOtpSender`, implemented by `LoggingOtpSender` | A real SMS provider replaces the mock by changing one registration. |
| Options pattern | `OtpOptions`, `AlatApiOptions` and others | Typed configuration, validated at start-up. |
| Typed HttpClient with a resilience pipeline | `AlatBankDirectoryClient` | Pooled connections, retries, timeouts and a circuit breaker. |
| Cache-aside | `BankService` and `LocationService`, using `HybridCache` | Avoids repeating slow upstream calls and database reads. |
| Separate reads and writes | `CustomerOnboardingService` writes, `CustomerQueryService` reads | Writes load tracked entities; reads go straight from SQL to response objects without change tracking. |
| Rich domain model | `Customer`, `OtpChallenge` | State only changes through methods that enforce the rules, e.g. an OTP can be used once and locks after too many attempts. |

## Design decisions

### Onboarding and the OTP

The brief says the OTP must be verified before onboarding counts as successful. Step 1 therefore saves the customer as `PendingVerification`, and only a correct OTP in step 2 sets `Onboarded`. The customer list only returns `Onboarded` customers.

The OTP handling:
- Codes come from the operating system's secure random number generator (`RandomNumberGenerator`).
- The database stores an HMAC-SHA256 hash of the code, keyed with a server secret. A plain hash would be useless here: a 6-digit code has only a million possible values, so anyone with the database could reverse it instantly.
- Codes are compared in constant time.
- A code expires after 5 minutes, works once, and locks after 5 wrong attempts. Sending a new code cancels the previous one.
- Each OTP comes with a random verification token that only the requester receives. Step 2 and resends must send it back, and a newer OTP makes the old token stop working. Without it, someone could re-submit step 1 with a victim's phone number and their own email and password; the victim would then receive the new code and, by entering it, confirm the other person's details.
- Resends wait 60 seconds, and the OTP endpoints have a per-IP rate limit, which limits both SMS cost and guessing.
- `rowversion` columns stop parallel guesses from getting past the attempt limit. Unique indexes turn two simultaneous registrations of the same phone into a 409 instead of a 500.
- The brief allows the SMS to be mocked, so `LoggingOtpSender` writes it to the log: `[MOCK SMS] To +234803****567: Your Wema Bank onboarding code is …`.

### The LGA must belong to the state

The API checks the rule against an in-memory list of states and LGAs, loaded from the database once and then cached, so the check needs no database call. The error names both places, e.g. `'Ikeja' is not an LGA in Abia State.`

The database enforces the rule too. `Customers` has a composite foreign key `(LgaId, StateId) → Lgas(Id, StateId)`, so a customer with an LGA from another state cannot be stored, even by a bug or a manual insert. An integration test checks this.

### Banks from ALAT

The service calls `GET https://wema-alatdev-apimgt.azure-api.net/alat-test/api/Shared/GetAllBanks` through a typed `HttpClient` with the standard resilience handler: retries with jitter, a 10-second timeout per attempt, 30 seconds in total, and a circuit breaker.

The JSON is read straight from the network stream with source-generated `System.Text.Json` and mapped to our own `BankResponse`, so a change in the upstream format does not reach our clients.

The upstream call takes about a second, so the list is cached for an hour with `HybridCache` and later requests take a few milliseconds. When many requests miss the cache at once, they share a single upstream call. Failures are not cached. If ALAT is down and nothing is cached, the endpoint returns 503.

### Efficiency and memory

In the database:
- `DbContext` instances are pooled (`AddDbContextPool`).
- Read queries use `AsNoTracking` and select only the columns the response needs.
- Every lookup has an index: phone, email, (customer, created) for the latest OTP, and (status, onboarded-at) for the customer list.
- IDs are sequential GUIDs, which keeps the clustered index from fragmenting.
- The customer list is paginated (100 per page at most), so a large customer table cannot produce a huge response.

In memory:
- Cached objects are immutable and marked `[ImmutableObject(true)]`, so `HybridCache` hands out the same instance on every hit instead of a copy. A unit test checks this.
- States and LGAs are cached for 24 hours, and `Cache-Control` headers let clients and proxies cache them too.
- Logging uses source-generated `[LoggerMessage]` methods, which skip formatting when a log level is off.
- Phone number parsing works on stack-allocated spans.
- Request bodies are capped at 64 KB.

The container uses a chiseled .NET image, which is small, has no shell and runs as a non-root user. The running API uses about 110 MB of memory.

### API conventions

- Errors use RFC 9457 problem details with a stable `code` (e.g. `otp.expired`), a `traceId`, and per-field `errors` for validation failures.
- Every endpoint accepts a `CancellationToken`.
- Status codes follow HTTP meaning: 202 when an OTP is sent, 409 for conflicts, 429 with `Retry-After` when rate limited.
- Enums are serialised as strings.
- Swagger is generated from XML comments, with examples.
- A global exception handler returns problem details and never exposes stack traces.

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

1. Only Nigerian mobile numbers are accepted, written as `080…`, `234…` or `+234…`; spaces and dashes are ignored. Numbers are stored in E.164 form (`+2348031234567`). Valid prefixes are 070, 080, 081, 090 and 091.
2. Only the phone number is verified, because that is all the brief asks for. The email is checked for format and uniqueness, but no verification email is sent.
3. The phone number identifies an onboarding. `verify-otp` and `resend-otp` take the phone number and the verification token from the latest step 1 or resend response. Submitting step 1 again with the same unverified phone number replaces the pending details, sends a new OTP and invalidates the old token, so an abandoned attempt cannot block the number forever. A client that loses its token starts step 1 again.
4. An unverified registration releases its email address after 24 hours (configurable). Until then, using that email with a different phone number returns `409 customer.email_pending_verification`.
5. "Returns all customers" is paginated: 20 per page by default, 100 at most. An unpaginated list would keep growing with the customer base and eventually cause memory and latency problems. The response includes `totalCount` and `totalPages`.
6. States and LGAs are identified by ID, which clients get from `/api/v1/states` and `/api/v1/states/{id}/lgas`. The data covers the 36 states, the FCT and 774 LGAs. It comes from [xosasx/nigerian-local-government-areas](https://github.com/xosasx/nigerian-local-government-areas) (MIT licence) and matches the official LGA count for every state. One name is corrected: the FCT's "Abuja" is listed as "Abuja Municipal".
7. Passwords must be 8 to 128 characters with at least one uppercase letter, one lowercase letter, one digit and one symbol. They are stored as ASP.NET Core Identity PBKDF2 hashes (HMAC-SHA512, 100,000 iterations) and are never returned or logged.
8. The ALAT API, as tested on 11 December 2026:
   - The portal says a subscription key (`Ocp-Apim-Subscription-Key`) is required, but the live endpoint answers without one. The key is optional configuration and is only sent when set.
   - The portal documents `result` as a single object, but the live API returns an array, with an extra `bankLogo` field. The client follows the live API.
   - Entries without a name or code are skipped.
   - Duplicate entries from ALAT are passed through as they are. For example, code `035` appears twice, as "ALATbyWEMA" and "WEMA BANK".
9. The endpoints have no authentication, since the brief doesn't mention any. In production the service would sit behind the bank's API gateway or identity provider, and the customer list would need a staff role.
10. The OTP appears in responses only in Development. `developmentOtp` exists so reviewers can test without an SMS provider, and the app refuses to start if `Otp:ExposeOtpInResponse` is enabled anywhere else.
11. Rate limits are per client IP. Behind a reverse proxy, forwarded headers would need to be configured so the limit applies to the real client IP.
12. The error responses differ depending on whether a phone number has started or finished onboarding, so a caller can tell which numbers are registered. That is normal for a sign-up flow, where the user needs to be told "this number is already registered"; the rate limits slow down anyone trying to check numbers in bulk.

## What production would add

These were out of scope for the assessment:
- a real SMS provider behind `IOtpSender`, ideally sent through an outbox so no OTP is lost;
- authentication and authorisation;
- OpenTelemetry traces and metrics;
- a shared Redis cache behind `HybridCache` when running more than one instance;
- migrations run as a deployment step instead of at start-up;
- secrets in Azure Key Vault.
