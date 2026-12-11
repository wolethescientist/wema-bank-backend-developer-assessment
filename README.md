# Wema Bank customer onboarding API

[![CI](https://github.com/wolethescientist/wema-bank-backend-developer-assessment/actions/workflows/ci.yml/badge.svg)](https://github.com/wolethescientist/wema-bank-backend-developer-assessment/actions/workflows/ci.yml)

This is my solution to the Wema Bank backend assessment. It's an ASP.NET Core service with three jobs: onboard a customer once they've proved they own their phone number with an OTP, list the customers who have finished onboarding, and pass through the bank list from the ALAT tech-test API. Data lives in SQL Server through Entity Framework Core, and every endpoint is documented in Swagger.

If you just want to see it working, the quick start below gets you to Swagger with one command, and the walkthrough after it takes a customer from sign-up to the customer list. The second half of this README explains how the code is organised and why I made the choices I did, and it ends with the assumptions I had to make where the brief left room for interpretation.

Contents: [quick start](#quick-start-with-docker) · [endpoints](#endpoints) · [walkthrough](#walkthrough-onboard-a-customer) · [prerequisites](#prerequisites) · [running without Docker](#running-the-api-without-docker) · [configuration](#configuration) · [database and migrations](#database-and-migrations) · [tests](#running-the-tests) · [architecture](#architecture) · [design decisions](#design-decisions) · [assumptions](#assumptions)

## Quick start with Docker

All you need is Docker Desktop (or Docker Engine with Compose v2). Copy the example environment file, give SQL Server a password, and start everything:

```bash
cp .env.example .env
# edit .env and set MSSQL_SA_PASSWORD, e.g. Local_Dev_Passw0rd! (8+ chars, upper, lower, digit, symbol; no ';')
docker compose up --build
```

Then open http://localhost:8080/swagger.

Compose starts SQL Server 2022 and the API. The API waits until the database is healthy, applies the EF Core migrations (which create the schema and seed the 36 states, the FCT and 774 LGAs), and runs in the `Development` environment. I chose Development for compose because it turns Swagger on and includes the OTP in the onboarding response, which means you can test the whole flow without a real SMS provider.

The first build has to download the .NET SDK and runtime images and every NuGet package, so give it a few minutes on a slow connection. After that, rebuilding after a code change takes under 10 seconds.

If you're on Apple Silicon, it's worth knowing that SQL Server only publishes x64 images. Docker Desktop runs it under emulation (`platform: linux/amd64` is already set in the compose file), so the database takes 15 to 30 seconds to start.

When you're done, `docker compose down` stops everything. Add `-v` if you also want to delete the database volume.

A few things that can go wrong:
- `all predefined address pools have been fully subnetted` means Docker has run out of network ranges, usually because of old networks left behind by other projects. `docker network prune` clears the ones no container is using.
- If port 1433 or 8080 is already taken on your machine, set `SQL_PORT` or `API_PORT` in `.env`.
- If the `api` container exits at start-up, `docker compose logs api` will tell you why. Nine times out of ten it's a wrong `MSSQL_SA_PASSWORD`, or one that contains `;`.

## Endpoints

Everything lives under `/api/v1`, and every error comes back in the same [RFC 9457 problem details format](#error-format), so a client only has to handle one error shape.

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

The states and LGAs endpoints aren't in the brief, but onboarding takes a `stateId` and an `lgaId`, and without them a client would have no way of knowing which IDs to send.

## Walkthrough: onboard a customer

Swagger is the easiest way to try this, but here is the same flow with curl so you can see each step:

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

Between steps 2 and 3 the customer exists, but only as pending, so they won't show up in the customer list until the OTP has been verified.

The error cases are where most of the rules live, so they're worth poking at too:
- `stateId: 1` (Abia) with `lgaId: 516` (Ikeja) returns 400 `location.lga_not_in_state`.
- Onboarding a phone number that has already been verified returns 409.
- A wrong OTP returns 400 `otp.invalid` and tells you how many attempts are left. After five wrong attempts the OTP is locked.
- Calling `resend-otp` again within 60 seconds returns 429 with a `Retry-After` header.
- Verifying with the right OTP but a different or older `verificationToken` returns 400 `otp.verification_token_mismatch`. The [design decisions](#onboarding-and-the-otp) explain why that token exists.

## Prerequisites

| Tool | Version | Needed for |
|---|---|---|
| [.NET SDK](https://dotnet.microsoft.com/download/dotnet/10.0) | 10.0 (LTS) | building, running and testing |
| [Docker](https://www.docker.com/products/docker-desktop/) | any recent version | SQL Server, the compose setup and the integration tests |
| SQL Server | 2019 or later | only if you'd rather use your own instance than Docker |

I targeted .NET 10 because it's the current long-term support release. A newer SDK such as .NET 11 will build the code, but running the API and the tests still needs the .NET 10 runtime, which comes with the .NET 10 SDK. On macOS that's `brew install --cask dotnet-sdk@10`.

## Running the API without Docker

If you'd rather run the API straight from the source with `dotnet run`, you still need a SQL Server somewhere. The simplest option is to start only the database container from compose:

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

Settings follow the usual ASP.NET Core order: `appsettings.json`, then `appsettings.{Environment}.json`, then user-secrets (Development only), then environment variables, with later sources winning. Environment variables use `__` for nesting, e.g. `ConnectionStrings__OnboardingDb`. Nothing secret is committed to the repository, and `.env` is git-ignored.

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

Every option is validated when the app starts. A typo in a setting stops the app straight away with a message saying what's wrong, which I find much easier to deal with than a failure on the first request that happens to use it.

## Database and migrations

The schema is managed with EF Core migrations in `src/Wema.Onboarding.Infrastructure/Persistence/Migrations`. The first migration creates the tables and seeds the states and LGAs. The second adds the verification token column described under [design decisions](#onboarding-and-the-otp).

| Table | Contents |
|---|---|
| `States` | The 36 states and the FCT, with fixed IDs |
| `Lgas` | The 774 LGAs, each linked to a state |
| `Customers` | Customers, with unique phone and email, status, PBKDF2 password hash and `rowversion` |
| `OtpChallenges` | Issued OTPs: keyed hashes of the code and the verification token, expiry, attempts, status and `rowversion` |

In Development and under Docker Compose the migrations run by themselves at start-up, so most of the time you won't need to think about them. If you've turned `Database:ApplyMigrationsOnStartup` off, apply them by hand:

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

There are two test projects. The unit tests need nothing but the SDK. The integration tests need Docker running, because they start their own throwaway SQL Server.

```bash
# Unit tests: no external dependencies, run in under a second (141 tests)
dotnet test --project tests/Wema.Onboarding.UnitTests

# Integration tests: need Docker running; Testcontainers starts a throwaway SQL Server (13 tests)
dotnet test --project tests/Wema.Onboarding.IntegrationTests

# Everything, with code coverage
dotnet test --coverage
```

Both use xUnit v3 on Microsoft.Testing.Platform (set in `global.json`), with NSubstitute for fakes and Shouldly for assertions.

The unit tests are where the business rules are proved. They check that an LGA must belong to the selected state, and that onboarding only completes after a correct OTP. Around that rule they cover expiry, the lock-out after too many attempts, single use, the resend cooldown, replaced codes and the verification token. They also cover duplicate phone numbers and emails, abandoned registrations, concurrency conflicts, phone number parsing and every validator. On the infrastructure side they test the bank list caching (one upstream call for many requests, and failures never cached), the ALAT client against the real response shape, the hashing and random generation used for OTPs and passwords, and the 774-LGA seed data.

The integration tests run the real API in memory against a real SQL Server. They go through the whole onboarding flow and the main error responses, check the health endpoints, and confirm that the database itself rejects an LGA from the wrong state and a duplicate phone number, even when the application code is bypassed.

GitHub Actions ([`ci.yml`](.github/workflows/ci.yml)) runs all of this on every push. It builds with warnings treated as errors, runs both test suites, checks that no model change is missing a migration, and builds the Docker image.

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

The solution follows clean architecture, which in practice means dependencies only point inwards. `Domain` holds the rules about customers and OTPs and depends on nothing. `Application` holds the use cases and only talks to the outside world through interfaces, so it knows nothing about EF Core, HTTP or SQL Server. `Infrastructure` implements those interfaces, and `Api` wires everything together. The payoff is that the onboarding logic can be unit tested without a database, and swapping something like the SMS sender touches one class.

These are the patterns I used and what each one buys:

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

The brief says the OTP must be verified before onboarding counts as successful, so I split onboarding into two steps. Step 1 saves the customer as `PendingVerification` and sends the code, and only a correct OTP in step 2 moves them to `Onboarded`. The customer list only ever returns `Onboarded` customers, which keeps half-finished sign-ups out of it.

Most of the OTP work went into handling the code safely:
- Codes come from the operating system's secure random number generator (`RandomNumberGenerator`).
- The database never stores the code itself, only an HMAC-SHA256 hash keyed with a server secret. A plain hash wouldn't be enough: there are only a million six-digit codes, so anyone holding the database could work out every code in moments. Without the key, the stored hashes are useless.
- Codes are compared in constant time, so response timing gives nothing away.
- A code expires after 5 minutes, works once, and locks after 5 wrong attempts. Sending a new code cancels the old one.
- Resends wait 60 seconds, and the OTP endpoints are rate limited per IP. Together these keep SMS costs down and make guessing impractical.
- `rowversion` columns stop parallel guesses from slipping past the attempt limit, and unique indexes turn two simultaneous registrations of the same phone into a 409 rather than a 500.
- The brief allows the SMS to be mocked, so `LoggingOtpSender` writes it to the log instead: `[MOCK SMS] To +234803****567: Your Wema Bank onboarding code is …`.

The verification token needs a little more explanation. If someone starts onboarding and then tries again, the second submission replaces the pending details. That's useful when a customer abandons a sign-up halfway, but it also means a stranger could re-submit step 1 with your phone number and their own email and password. A fresh code would then arrive on your phone, and if you entered it, you'd be confirming their details. To prevent that, every OTP comes with a random verification token that only the person who requested it receives. Step 2 and resends have to send it back, and a newer OTP makes the old token stop working. The stranger gets a token but never sees the code, and you have the code but your old token no longer matches, so neither of you can confirm the stranger's details. A wrong token doesn't use up any of the five attempts.

### The LGA must belong to the state

The API checks this rule against an in-memory list of states and LGAs that's loaded from the database once and then cached, so checking it costs no database call. When it fails, the message names both places, e.g. `'Ikeja' is not an LGA in Abia State.`, which is much more useful to a client than a bare "invalid LGA".

I didn't want the rule to depend on the application code alone, so the database enforces it too. `Customers` has a composite foreign key `(LgaId, StateId) → Lgas(Id, StateId)`, which means a customer with an LGA from another state simply can't be stored, whether through a bug or a manual insert. One of the integration tests tries exactly that and checks the database refuses.

### Banks from ALAT

The service calls `GET https://wema-alatdev-apimgt.azure-api.net/alat-test/api/Shared/GetAllBanks` through a typed `HttpClient` with the standard resilience handler: retries with jitter, a 5-second timeout per attempt, 12 seconds in total, and a circuit breaker.

The JSON is read straight from the network stream with source-generated `System.Text.Json` and mapped to our own `BankResponse`, so if ALAT changes its response format, our clients don't notice.

The upstream call takes about a second and the bank list rarely changes, so I cache it for an hour with `HybridCache`, and repeat requests come back in a few milliseconds. If many requests miss the cache at the same moment, they share a single upstream call rather than all hitting ALAT at once. If ALAT goes down after we've fetched the list at least once, the service answers with the last list it got and asks ALAT again a minute later. Only if ALAT has never answered since the service started does the endpoint return a 503.

### Efficiency and memory

The brief asked for an efficient service, so I tried to keep both database work and memory use low.

On the database side, `DbContext` instances are pooled (`AddDbContextPool`). Read queries use `AsNoTracking` and select only the columns the response needs. Every lookup has an index behind it: phone, email, (customer, created) for the latest OTP, and (status, onboarded-at) for the customer list. IDs are sequential GUIDs so the clustered index doesn't fragment. The customer list is paginated at 100 per page at most, so even a very large customer table can't produce a huge response.

In memory, cached objects are immutable and marked `[ImmutableObject(true)]`, which lets `HybridCache` hand out the same instance on every hit instead of a fresh copy; a unit test checks this. States and LGAs are cached for 24 hours, and `Cache-Control` headers let clients and proxies cache them as well. Logging uses source-generated `[LoggerMessage]` methods, which skip formatting entirely when a log level is switched off. Phone number parsing works on stack-allocated spans, and request bodies are capped at 64 KB.

The container uses a chiseled .NET image, which is small, has no shell and runs as a non-root user. The running API sits at about 110 MB of memory.

### API conventions

I tried to make the API predictable for whoever builds a client against it:
- Errors use RFC 9457 problem details with a stable `code` (e.g. `otp.expired`), a `traceId` for finding the request in the logs, and per-field `errors` for validation failures.
- Every endpoint accepts a `CancellationToken`, so abandoned requests stop doing work.
- Status codes mean what HTTP says they mean: 202 when an OTP is sent, 409 for conflicts, 429 with `Retry-After` when a limit is hit.
- Enums are serialised as strings, so responses read as `"Onboarded"` rather than `2`.
- Swagger is generated from XML comments, with examples.
- A global exception handler turns anything unexpected into problem details and never exposes a stack trace.

### Error format

This is what a client sees when the LGA doesn't match the state:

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

The brief leaves some details open, so here is how I filled them in:

1. Only Nigerian mobile numbers are accepted, written as `080…`, `234…` or `+234…`, with spaces and dashes ignored. Whatever the input format, numbers are stored in E.164 form (`+2348031234567`), so the same number can't be registered twice by writing it differently. Valid prefixes are 070, 080, 081, 090 and 091.
2. Only the phone number is verified, because that's all the brief asks for. The email is checked for format and uniqueness, but no verification email is sent.
3. The phone number identifies an onboarding. `verify-otp` and `resend-otp` take the phone number and the verification token from the latest step 1 or resend response. Submitting step 1 again with the same unverified phone number replaces the pending details, sends a new OTP and invalidates the old token, so an abandoned attempt can't block the number forever. A client that loses its token just starts step 1 again.
4. An unverified registration releases its email address after 24 hours (configurable). Until then, using that email with a different phone number returns `409 customer.email_pending_verification`.
5. "Returns all customers" is paginated, with 20 per page by default and 100 at most. A list that returned everyone at once would keep growing with the customer base until it became a memory and latency problem. The response includes `totalCount` and `totalPages`, so a client can still walk through everyone.
6. States and LGAs are identified by ID, which clients get from `/api/v1/states` and `/api/v1/states/{id}/lgas`. The data covers the 36 states, the FCT and 774 LGAs. It comes from [xosasx/nigerian-local-government-areas](https://github.com/xosasx/nigerian-local-government-areas) (MIT licence), and I checked it against the official LGA count for every state. One name is corrected: the FCT's "Abuja" is listed as "Abuja Municipal".
7. Passwords must be 8 to 128 characters with at least one uppercase letter, one lowercase letter, one digit and one symbol. They're stored as ASP.NET Core Identity PBKDF2 hashes (HMAC-SHA512, 100,000 iterations) and are never returned or logged.
8. The ALAT API didn't behave quite as its portal describes. As tested on 11 December 2026:
   - The portal says a subscription key (`Ocp-Apim-Subscription-Key`) is required, but the live endpoint answers without one. I made the key optional configuration that's only sent when set.
   - The portal documents `result` as a single object, but the live API returns an array, with an extra `bankLogo` field. The client follows what the live API actually returns.
   - Entries without a name or code are skipped.
   - Duplicate entries from ALAT are passed through as they are. For example, code `035` appears twice, as "ALATbyWEMA" and "WEMA BANK".
9. The endpoints have no authentication, since the brief doesn't mention any. In production this service would sit behind the bank's API gateway or identity provider, and the customer list would need a staff role.
10. The OTP appears in responses only in Development. `developmentOtp` exists so reviewers can test without an SMS provider, and the app refuses to start if `Otp:ExposeOtpInResponse` is switched on anywhere else.
11. Rate limits are per client IP. Behind a reverse proxy, forwarded headers would need configuring so the limit applies to the real client IP and not the proxy's.
12. The error responses differ depending on whether a phone number has started or finished onboarding, so a caller can tell which numbers are registered. That's normal for a sign-up flow, where the user has to be told "this number is already registered", and the rate limits slow down anyone trying to check numbers in bulk.

## What production would add

Some things were out of scope for an assessment but would be next on my list for a real deployment:
- a real SMS provider behind `IOtpSender`, ideally sent through an outbox so no OTP is ever lost;
- authentication and authorisation;
- OpenTelemetry traces and metrics;
- a shared Redis cache behind `HybridCache` once more than one instance is running;
- migrations run as a deployment step instead of at start-up;
- secrets in Azure Key Vault.
