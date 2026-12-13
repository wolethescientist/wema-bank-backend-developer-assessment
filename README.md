# Wema Bank customer onboarding API

[![CI](https://github.com/wolethescientist/wema-bank-backend-developer-assessment/actions/workflows/ci.yml/badge.svg)](https://github.com/wolethescientist/wema-bank-backend-developer-assessment/actions/workflows/ci.yml)

This is my solution to the Wema Bank backend assessment. It's an ASP.NET Core service with three jobs: onboard a customer once they've proved they own their phone number with an OTP, list the customers who have finished onboarding, and pass through the bank list from the ALAT tech-test API. Data lives in SQL Server through Entity Framework Core, and every endpoint is documented in Swagger.

The README follows the order the brief asks for. The setup instructions come first: prerequisites, configuration, database setup and migrations, then running the API and the tests. After that comes a walkthrough of the endpoints, a short section on how the code is organised, and the assumptions I made where the brief left room for interpretation.

Contents: [setup instructions](#setup-instructions) · [prerequisites](#1-prerequisites) · [configuration](#2-configuration) · [database setup and migrations](#3-database-setup-and-migrations) · [running the API](#4-running-the-api) · [running the tests](#5-running-the-tests) · [trying it out](#trying-it-out) · [how it works](#how-it-works) · [assumptions](#assumptions)

## Setup instructions

The quickest way to run everything is Docker: install the prerequisites, create the `.env` file, and run `docker compose up --build`. The five steps below go through each part in order, starting from a copy of the repository:

```bash
git clone https://github.com/wolethescientist/wema-bank-backend-developer-assessment.git
cd wema-bank-backend-developer-assessment
```

### 1. Prerequisites

| Tool | Version | Needed for |
|---|---|---|
| [Docker](https://www.docker.com/products/docker-desktop/) | any recent version, with Compose v2 | SQL Server, the compose setup and the integration tests |
| [.NET SDK](https://dotnet.microsoft.com/download/dotnet/10.0) | 10.0 (LTS) | running the API without Docker, and running the tests |
| SQL Server | 2019 or later | only if you'd rather use your own instance than Docker |

To run the API with Docker, Docker is all you need. The .NET SDK is only needed to run the API straight from the source or to run the tests.

I targeted .NET 10 because it's the current long-term support release. A newer SDK such as .NET 11 will build the code, but running the API and the tests still needs the .NET 10 runtime, which comes with the .NET 10 SDK. On macOS that's `brew install --cask dotnet-sdk@10`.

### 2. Configuration

Copy the example environment file and give SQL Server a password. That's the only value you have to fill in:

```bash
cp .env.example .env
# edit .env and set MSSQL_SA_PASSWORD, e.g. Local_Dev_Passw0rd! (8+ chars, upper, lower, digit, symbol; no ';')
```

`.env` is git-ignored, so the password never ends up in the repository. These are the values it holds:

| Variable | Required | Notes |
|---|---|---|
| `MSSQL_SA_PASSWORD` | yes | The SQL Server `sa` password. Docker Compose uses it to start SQL Server and to build the API's connection string. |
| `OTP_HASHING_KEY` | no, under Docker | Secret used to hash stored OTPs, at least 32 characters. Left empty, a random key is used for each run. |
| `ALAT_SUBSCRIPTION_KEY` | no | Leave it empty. ALAT's portal lists a subscription key, but the endpoint currently works without one. |
| `API_PORT` / `SQL_PORT` | no | The ports on your machine, `8080` and `1433` by default. |

Inside the app, settings follow the usual ASP.NET Core order: `appsettings.json`, then `appsettings.{Environment}.json`, then user-secrets (Development only), then environment variables, with later sources winning. Environment variables use `__` for nesting, e.g. `ConnectionStrings__OnboardingDb`. Nothing secret is committed to the repository. The settings you might want to change are:

| Setting | Default | Notes |
|---|---|---|
| `ConnectionStrings:OnboardingDb` | none | Required. The SQL Server connection string. Docker Compose sets it for you. |
| `Database:ApplyMigrationsOnStartup` | `false` (`true` in Development) | Applies EF migrations at start-up. |
| `Swagger:Enabled` | `false` (`true` in Development) | Serves Swagger UI at `/swagger`. |
| `Otp:Length` / `Lifetime` / `MaxAttempts` / `ResendCooldown` | `6` / `00:05:00` / `5` / `00:01:00` | The OTP policy. |
| `Otp:HashingKey` | none | Secret used to hash stored OTPs, at least 32 characters. Required outside Development. In Development an empty key is replaced by a random one for each run. |
| `Otp:ExposeOtpInResponse` | `false` (`true` in Development) | Includes the OTP in responses for testing. The app refuses to start if this is on outside Development. |
| `Onboarding:PendingRegistrationTtl` | `1.00:00:00` | How long an unverified registration keeps its email address reserved. |
| `AlatApi:BaseUrl` | `https://wema-alatdev-apimgt.azure-api.net/alat-test/` | The ALAT tech-test API gateway. |
| `AlatApi:SubscriptionKey` | none | Optional `Ocp-Apim-Subscription-Key`, only sent when set (see [assumptions](#assumptions)). |
| `BankDirectory:CacheDuration` | `01:00:00` | How long the bank list is cached. |
| `RateLimiting:OtpPermitLimit` / `OtpWindow` / `GlobalPermitsPerMinute` | `10` / `00:01:00` / `300` | Rate limits per client IP. |

Every option is validated when the app starts. A typo in a setting stops the app straight away with a message saying what's wrong, which I find much easier to deal with than a failure on the first request that happens to use it.

### 3. Database setup and migrations

With Docker Compose there is nothing to do here: SQL Server 2022 starts in a container, and the API applies the migrations itself when it starts. The same happens when you run the API in Development without Docker.

The schema is managed with EF Core migrations in `src/Wema.Onboarding.Infrastructure/Persistence/Migrations`. The first migration creates the tables and seeds the 36 states, the FCT and 774 LGAs. The second adds the verification token column described under [how it works](#onboarding-and-the-otp).

| Table | Contents |
|---|---|
| `States` | The 36 states and the FCT, with fixed IDs |
| `Lgas` | The 774 LGAs, each linked to a state |
| `Customers` | Customers, with unique phone and email, status, PBKDF2 password hash and `rowversion` |
| `OtpChallenges` | Issued OTPs: keyed hashes of the code and the verification token, expiry, attempts, status and `rowversion` |

If you've turned `Database:ApplyMigrationsOnStartup` off, or you're using your own SQL Server, apply the migrations by hand:

```bash
dotnet tool restore   # installs the pinned dotnet-ef from dotnet-tools.json
dotnet build          # dotnet-ef needs the projects restored and built first

dotnet ef database update \
  --project src/Wema.Onboarding.Infrastructure \
  --startup-project src/Wema.Onboarding.Api \
  --connection "Server=localhost,1433;Database=WemaOnboarding;User Id=sa;Password=<password>;TrustServerCertificate=true"

# Or generate an idempotent SQL script for a DBA to run:
dotnet ef migrations script --idempotent --output migrate.sql \
  --project src/Wema.Onboarding.Infrastructure --startup-project src/Wema.Onboarding.Api
```

### 4. Running the API

**With Docker (recommended)**

```bash
docker compose up --build
```

Then open http://localhost:8080/swagger.

Compose starts SQL Server and the API. The API waits until the database is healthy, applies the migrations, and runs in the `Development` environment. I chose Development for compose because it turns Swagger on and includes the OTP in the onboarding response, which means you can test the whole flow without a real SMS provider.

The first build has to download the .NET SDK and runtime images and every NuGet package, so give it a few minutes on a slow connection. After that, rebuilding after a code change takes under 10 seconds.

If you're on Apple Silicon, it's worth knowing that SQL Server only publishes x64 images. Docker Desktop runs it under emulation (`platform: linux/amd64` is already set in the compose file), so the database takes 15 to 30 seconds to start.

When you're done, `docker compose down` stops everything. Add `-v` if you also want to delete the database volume.

A few things that can go wrong:
- `all predefined address pools have been fully subnetted` means Docker has run out of network ranges, usually because of old networks left behind by other projects. `docker network prune` clears the ones no container is using.
- If port 1433 or 8080 is already taken on your machine, set `SQL_PORT` or `API_PORT` in `.env`.
- If the `api` container exits at start-up, `docker compose logs api` will tell you why. Nine times out of ten it's a wrong `MSSQL_SA_PASSWORD`, or one that contains `;`.

**Without Docker**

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

### 5. Running the tests

The tests live in two projects under `tests/`. The unit tests need nothing but the .NET SDK. The integration tests also need Docker running, because they start their own throwaway SQL Server.

```bash
# Unit tests: no external dependencies, run in under a second (152 tests)
dotnet test --project tests/Wema.Onboarding.UnitTests

# Integration tests: need Docker running; Testcontainers starts a throwaway SQL Server (13 tests)
dotnet test --project tests/Wema.Onboarding.IntegrationTests

# Everything, with code coverage
dotnet test --coverage
```

**Unit tests** (`tests/Wema.Onboarding.UnitTests`) check one piece of code at a time, with the database and ALAT replaced by test doubles. The folders mirror the projects they test:

| File | Tests | What it checks |
|---|---|---|
| `Domain/NigerianPhoneNumberTests.cs` | 25 | Which phone formats and prefixes are accepted or rejected, and how numbers are masked in logs |
| `Domain/CustomerTests.cs` | 8 | A customer starts as pending, can complete onboarding only once, and needs a phone, email and password |
| `Domain/OtpChallengeTests.cs` | 11 | An OTP expires, works once, counts wrong attempts, locks after five, and is tied to its verification token |
| `Application/CustomerOnboardingServiceTests.cs` | 28 | The onboarding flow: starting, verifying and resending, the LGA rule, duplicate phones and emails, cooldowns, and wrong, expired or locked OTPs |
| `Application/LocationTests.cs` | 8 | The LGA must belong to the selected state, and the state and LGA lists |
| `Application/ValidatorTests.cs` | 34 | Request validation: password strength, email, phone number, OTP format and paging |
| `Application/BankServiceTests.cs` | 5 | The bank list is cached, and the last list is served when ALAT fails |
| `Infrastructure/AlatBankDirectoryClientTests.cs` | 8 | Reading ALAT's response, and handling ALAT's errors |
| `Infrastructure/SecurityAndSeedTests.cs` | 25 | OTP hashing and generation, password hashing, the hashing key check at start-up, and the state and LGA seed data |

**Integration tests** (`tests/Wema.Onboarding.IntegrationTests/OnboardingApiTests.cs`, 13 tests) run the real API against a real SQL Server and call it over HTTP. They go through the whole onboarding flow from sign-up to the customer list, check the error responses for a wrong-state LGA, invalid fields, duplicates, wrong OTPs and the resend cooldown, read states and LGAs from the seeded database, serve banks during an ALAT outage, and check that the database itself rejects an LGA from the wrong state and a duplicate phone number.

When the tests run, the results are printed in the terminal; they aren't stored in the repository. GitHub Actions ([`ci.yml`](.github/workflows/ci.yml)) runs all 165 tests on every push, and the badge at the top of this page shows the latest result. Each run also keeps HTML reports listing every test and its outcome: open the run under the Actions tab and download `test-reports` from its Artifacts section.

## Trying it out

Everything lives under `/api/v1`, and every error comes back in the same RFC 9457 problem details format, with a stable `code` such as `otp.expired`, so a client only has to handle one error shape.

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

Swagger is the easiest way to try the flow, but here it is with curl so you can see each step:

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
- Verifying with the right OTP but a different or older `verificationToken` returns 400 `otp.verification_token_mismatch`. [How it works](#onboarding-and-the-otp) explains why that token exists.

## How it works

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

The solution follows clean architecture. `Domain` holds the rules about customers and OTPs, `Application` holds the use cases and talks to the database and outside services only through interfaces, `Infrastructure` implements those interfaces, and `Api` exposes everything over HTTP. Because of that split, the onboarding logic can be unit tested without a database.

The main patterns are repository and unit of work for data access, a result type for expected failures instead of exceptions, a strategy interface (`IOtpSender`) so the mock SMS sender can be swapped for a real provider, and the options pattern for settings, which are all validated at start-up.

### Onboarding and the OTP

The brief says the OTP must be verified before onboarding counts, so onboarding has two steps. Step 1 saves the customer as `PendingVerification` and sends a code; only a correct code in step 2 marks them `Onboarded`. The customer list only returns `Onboarded` customers.

The code is six random digits from a secure generator. The database stores a keyed hash of it, never the code itself. It expires after 5 minutes, works once, and locks after 5 wrong attempts. Resends wait 60 seconds and the OTP endpoints are rate limited, which keeps SMS costs down and makes guessing impractical. As the brief allows, the SMS is mocked: the message is written to the API log.

Step 1 also returns a verification token, which steps 2 and resends must send back. Without it, someone could re-submit step 1 with your phone number and their own email and password, and the code that then arrives on your phone would confirm their details instead of yours. With the token, only the person who made the latest request can complete it.

### The LGA must belong to the state

The API checks this against a cached list of states and LGAs, so it costs no database call, and the error names both places, e.g. `'Ikeja' is not an LGA in Abia.` The database enforces the same rule with a composite foreign key on `(LgaId, StateId)`, so a mismatched customer can't be stored even if the application check were bypassed.

### Banks from ALAT

The service calls ALAT's `GetAllBanks` operation, the one listed as "Get Banks" in the portal, through a typed `HttpClient` with retries and timeouts, and returns the banks as its own `BankResponse` list. ALAT takes about a second to answer and the list rarely changes, so the result is cached for an hour. If ALAT goes down after the service has fetched the list once, the service answers with the last list it got and tries ALAT again a minute later. If ALAT has never answered since the service started, the endpoint returns a 503 saying ALAT's endpoint is unavailable, so it's clear the outage is upstream.

**ALAT's endpoint has been down since 11 December**

When I first tested ALAT's GetAllBanks endpoint, on 11 December 2026 at 3:01 pm, it answered 200 OK in about a second with 499 banks. It was a plain request, with no subscription key and no extra headers. I then built the banks endpoint on top of it and tested it the same afternoon, and it returned all 499 banks as well.

About six hours later, at around 9:16 pm, ALAT's endpoint started failing, and it has failed every time I've tried since, up to 14 December. It waits about 22 seconds and then answers 500 Internal Server Error. I've tried both versions of the API, v1 and v2, with no key, with a made-up subscription key, and with the extra Cache-Control header that the portal's test console sends, and all of them fail the same way. Other addresses on the same gateway answer straight away, so the problem is in ALAT's service behind the gateway, not in how the request is made.

While ALAT is down, the banks endpoint returns a 503 whose message says ALAT's GetAllBanks endpoint is unavailable. As soon as ALAT answers again, the endpoint returns the bank list with no change needed.

### Performance

Read queries don't track entities and select only the columns they need, every lookup is backed by an index, and the customer list is paginated so it stays small however many customers there are. Reference data and the bank list are cached in memory. The Docker image is a small chiseled .NET image, and the running API uses about 110 MB of memory.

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
