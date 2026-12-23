# Operations

## Local development

Prerequisites: .NET SDK 10, Node 22+, Docker (for the database and for the integration tests).

```bash
# 1. SQL Server (any 2019+ instance works; this one is disposable)
docker run -d --name hcmsql -e ACCEPT_EULA=Y -e MSSQL_SA_PASSWORD='<a strong password>' -p 1433:1433 mcr.microsoft.com/mssql/server:2022-latest

# 2. API on http://localhost:5224 — migrates, seeds reference data and the demo tenant on first start
cd src/HCM.API
ConnectionStrings__Default="Server=localhost,1433;Database=WorkiveHcm;User Id=sa;Password=<password>;TrustServerCertificate=True" \
  dotnet run

# 3. Web on http://localhost:5173 (proxies /api, /hubs, /health and /openapi to the API)
cd web && npm ci && npm run dev
```

To use PostgreSQL (14 or later) instead of SQL Server, start one and point the API at it. The provider is picked from the connection string:

```bash
docker run -d --name hcmpg -e POSTGRES_PASSWORD='<password>' -p 5432:5432 postgres:17-alpine
ConnectionStrings__Default="Host=localhost;Database=workive;Username=postgres;Password=<password>" dotnet run
```

On PostgreSQL, tables and columns are lower-case (`employees.firstname`), text columns use `citext` so searches and unique keys stay case-insensitive as on SQL Server, and optimistic concurrency uses an application-maintained `rowversion` column.

`appsettings.Development.json` supplies development-only JWT and encryption keys, in-memory Hangfire storage and the demo seed. Never reuse those keys anywhere else.

Useful URLs while the API runs:

| URL | What |
|---|---|
| `/scalar` | Interactive API reference |
| `/openapi/v1.json` | OpenAPI document |
| `/jobs` | Hangfire dashboard (platform admins; open in development) |
| `/health/live`, `/health/ready` | Liveness, and readiness (database and cache) |

### Demo tenant

With `Seed:Demo=true`, the tenant `demo` (Workive Demo Group) is created. It has a UAE entity (Workive Demo FZ-LLC, AED) and an India entity (Workive Demo India Pvt Ltd, INR), 24 employees with org structure, salaries, leave balances, attendance, payroll runs, assets and requests. Every login below uses the password from `Seed:DemoPassword` (`Demo@Workive2026` in development) with organization `demo`:

| E-mail | Role |
|---|---|
| `admin@demo-hcm.example` | Tenant administrator (no employee record) |
| `hr@demo-hcm.example` | HR director, UAE (HR group) |
| `finance@demo-hcm.example` | Finance manager (payroll approval) |
| `payroll@demo-hcm.example` | Payroll specialist |
| `it@demo-hcm.example` | IT manager (asset management) |
| `manager@demo-hcm.example` | Sales manager (line manager) |
| `employee@demo-hcm.example` | Account executive (employee self-service) |
| `ceo@demo-hcm.example` | CEO |
| `india.head@`, `india.hr@`, `india.manager@`, `india.employee@demo-hcm.example` | Same roles in the India entity |

The same switch also creates the tenant `mnc` (Meridian Global Group), a fictional multinational with legal entities in the UAE, Saudi Arabia, India, the United Kingdom, Singapore and the United States: 11 branches, about 160 employees with salaries, bank accounts, contracts, shifts per country and opening leave balances. Sign in with organization `mnc` and the same password:

| E-mail (`@mnc-hcm.example`) | Role |
|---|---|
| `admin` | Tenant administrator (no employee record) |
| `ceo` | Group CEO (Dubai); every country head reports here |
| `chro` | Group Chief People Officer: HR for all countries |
| `cfo` | Group CFO (London): finance approvals for all countries |
| `payroll` | Group payroll lead (Bengaluru): payroll for all countries |
| `it` | Group IT director: assets |
| `auditor` | External auditor: read-only, no employee record |
| `ae.head`, `sa.head`, `in.head`, `uk.head`, `sg.head`, `us.head` | Country heads |
| `ae.hr`, `sa.hr`, `in.hr`, `uk.hr`, `sg.hr`, `us.hr` | Country HR leads, scoped to their own country |
| `ae.manager` … `us.manager` | Line managers |
| `ae.employee` … `us.employee` | Employees (self-service) |

Never enable `Seed:Demo` in production.

### Country packs

Adding a country to a tenant (on sign-up, or with the first legal entity in that country) brings its leave types, public holidays and pay components. Payroll applies the country's statutory rule:

| Country | Statutory payroll | End of service | Tax year |
|---|---|---|---|
| UAE | GPSSA pension for nationals | Gratuity (21/30 days per year, capped) | January |
| Saudi Arabia | GOSI annuities and SANED for Saudis, occupational hazards for all | Labour Law arts. 84–85, reduced on resignation | January |
| India | EPF, ESI, Professional Tax by state, TDS (new regime) | Gratuity Act | April |
| United Kingdom | PAYE (cumulative, 1257L; month 1 without pay history), Class 1 NI, auto-enrolment pension | Statutory redundancy pay | April |
| Singapore | CPF by age band with the ordinary-wage ceiling, Skills Development Levy | None (contractual) | January |
| United States | Federal withholding (single filer), Social Security, Medicare, FUTA; state tax where a flat rate is configured | None (at will) | January |

Rates, thresholds and bands are defaults in each country's statutory settings (Administration → Countries) and can be changed there without a release; review them each tax year. Islamic and some festival holiday dates are expected dates and should be confirmed when announced.

## Configuration reference

All settings can come from `appsettings.json`, environment variables (`Section__Key`) or any other ASP.NET Core configuration source.

| Key | Required | Notes |
|---|---|---|
| `ConnectionStrings:Default` | yes | SQL Server or PostgreSQL connection string. PostgreSQL accepts keyword form (`Host=…;Database=…;Username=…;Password=…`) or a URL (`postgresql://user:password@host:5432/db`, as Railway, Heroku and Render provide) |
| `Database:Provider` | | `SqlServer` or `PostgreSql`. Detected from the connection string when unset |
| `Jwt:SigningKey` | yes | 32+ random characters. `Jwt:Issuer` / `Jwt:Audience` default to `workive-hcm` |
| `Encryption:Key` or `Encryption:Keys:{id}` | yes | Base64 of 32 random bytes. To rotate, add a new id under `Keys`, set `Encryption:ActiveKeyId` to it and keep the old keys so existing data can still be decrypted |
| `App:PublicUrl` | yes | Used in e-mails, payment redirects and links |
| `App:BaseDomains` | yes | Comma-separated; `{tenant}.{base}` resolves the tenant from the host name |
| `App:ProxyHops` | | Number of trusted reverse proxies, used for forwarded headers |
| `Cors:Origins` | | Only needed when the PWA is served from another origin |
| `Redis:Configuration` | | Distributed cache, shared data-protection keys and SignalR backplane. Empty means in-memory, which is fine for a single instance. Rate limits are always counted per instance |
| `Database:AutoMigrate` | | Apply migrations at start-up (`true` in `appsettings.json`) |
| `Jobs:Storage` | | `Database` (default: Hangfire tables in the app database, schema `jobs` on PostgreSQL) or `InMemory` |
| `Jobs:RunServer`, `Jobs:Workers`, `Jobs:RegisterRecurring` | | Run Hangfire workers in this instance. You can split web and worker roles across instances |
| `Storage:Provider` | | `Local` (`Storage:LocalPath`) or `S3` (`Storage:S3:Endpoint`, `Bucket`, `Region`, `AccessKey`, `SecretKey`; works with any S3-compatible store) |
| `Smtp:*` | | `Host`, `Port`, `EnableSsl`, `UserName`, `Password`, `From`, `FromName`. With no host, e-mails are logged instead of sent |
| `Messaging:Twilio:*` | | `AccountSid`, `AuthToken`, `SmsFrom`, `WhatsAppFrom` |
| `Push:VapidPublicKey`, `Push:VapidPrivateKey`, `Push:Subject` | | Web Push |
| `Payments:Stripe:SecretKey`, `Payments:Stripe:WebhookSecret` | outside development | Subscription billing |
| `Payments:Razorpay:KeyId`, `Payments:Razorpay:KeySecret` (or `RAZORPAY_KEY_ID`, `RAZORPAY_KEY_SECRET`) | | Razorpay Standard Checkout for subscription invoices in `Payments:Razorpay:Currencies` (default `INR`; comma-separated). Turn on automatic capture in the Razorpay dashboard |
| `Payments:AllowDevelopmentGateway` | | `true` lets a self-hosted demo start without Stripe; plan changes are then approved immediately and nothing is charged |
| `Auth:Google:ClientId`, `Auth:Microsoft:ClientId` | | Enable "Sign in with Google / Microsoft" |
| `Seed:Platform` | | Seed plans, countries, menus, reports, dashboards and templates (default `true`; idempotent) |
| `Seed:Demo`, `Seed:DemoPassword` | | Demo tenant (development and demos only) |
| `Platform:AdminEmail`, `Platform:AdminPassword`, `Platform:AdminName` | | Creates the first platform admin if they do not exist yet. They sign in with the organization field empty and must change the password. Remove the password from configuration afterwards |
| `RateLimits:SensitivePerMinute`, `RateLimits:BurstPerClient`, `RateLimits:PerSecondPerClient` | | Defaults: 10, 200, 20 |
| `Webhooks:AllowPrivateNetworks` | | Allow webhook targets on private IP ranges (`false` by default, to block SSRF) |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | | Export traces and metrics over OTLP |

## Docker

The `Dockerfile` builds the PWA (Node 22) and publishes the API (.NET 10 SDK) into one `aspnet:10.0` image:
- It listens on port 8080 and runs as the non-root `app` user.
- It includes DejaVu and Noto fonts, so PDFs render Arabic.
- It has a health check on `/health/live`.

```bash
cp .env.example .env     # fill in every CHANGE-ME value
docker compose up --build
# → http://localhost:8080 ; demo organization "demo" when SEED_DEMO=true
```

`docker-compose.yml` runs SQL Server 2022, Redis 7 and the app with named volumes for database, cache and uploaded files. For production, set `SEED_DEMO=false` and `ALLOW_DEV_PAYMENTS=false`, provide the Stripe keys, and put a TLS-terminating proxy in front (set `App:ProxyHops`).

### Production checklist

- Generate unique `JWT_SIGNING_KEY` and `ENCRYPTION_KEY` values, keep them in a secret store, and back up the encryption keys. Data encrypted under a lost key cannot be recovered.
- Use a managed SQL Server or PostgreSQL with point-in-time backups.
- Set `Redis:Configuration` whenever more than one API instance runs (shared cache, data-protection keys and SignalR backplane).
- Use S3 (or compatible) storage when instances do not share a disk.
- Configure SMTP, and optionally Twilio and VAPID keys.
- Add a wildcard DNS record and certificate for `*.{base domain}` if tenants use sub-domains.
- Point OpenTelemetry at your collector.

## Tests

| Suite | Command | Needs |
|---|---|---|
| Domain (leave maths, payroll country rules, workflow engine, shifts) | `dotnet test tests/HCM.Domain.Tests` | — |
| Application (expression engine, validators, pipeline behaviours) | `dotnet test tests/HCM.Application.Tests` | — |
| Integration (real API + SQL Server in Testcontainers: auth, tenant isolation, platform admin, payroll calculation, country provisioning, every report, dataset field, aggregate and filter) | `dotnet test tests/HCM.Integration.Tests` | Docker |
| Integration on PostgreSQL (same suite) | `HCM_TEST_PROVIDER=PostgreSql dotnet test tests/HCM.Integration.Tests` | Docker |

To run the integration suite against a server you already have, set `HCM_TEST_CONNECTION` to its connection string (with `HCM_TEST_PROVIDER` for PostgreSQL). Each run creates and drops its own database.
| Web (CSV parser, formatting, permission catalogue in sync with the API, en/ar key parity) | `cd web && npm test` | — |

`dotnet test HCM.sln` runs all three .NET suites.

## Continuous integration

`.github/workflows/ci.yml` runs on every push and pull request:
1. **backend**: restore, Release build, unit tests with coverage, then the integration tests twice, on SQL Server and on PostgreSQL (Docker is available on `ubuntu-latest`). Test results are uploaded as an artifact.
2. **web**: `npm ci`, `vue-tsc -b`, `npm test`, `npm run build`.
3. **image**: builds the Docker image with BuildKit layer caching (not pushed), after both jobs pass.

## Monitoring and backups

| What | Where | Setup |
|---|---|---|
| Server errors | Railway → app → Logs (Serilog), or any OpenTelemetry backend via `OTEL_EXPORTER_OTLP_ENDPOINT` | None |
| Browser errors | Same logs, category `HCM.ClientErrors` ("Browser error …"). The web app reports uncaught errors, failed renders and router failures, at most 10 per page load | None |
| Uptime | GitHub Actions workflow **Uptime** checks `/health/ready` and the sign-in page every 30 minutes; a failure emails the repository owner | Optional repository variable `APP_URL` (defaults to the Railway host) |
| Database backups | GitHub Actions workflow **Database backup** runs `pg_dump` nightly, encrypts the dump (AES-256) and keeps it as an artifact for 30 days. The run **fails** until both secrets are set | Repository secrets `DATABASE_PUBLIC_URL` (Railway → Postgres → Variables) and `BACKUP_PASSPHRASE` (at least 20 characters; keep a copy outside GitHub). On Railway Pro, also turn on Postgres → Backups |

Restore a backup: download the `workive-db-…` artifact, decrypt it with `openssl enc -d -aes-256-cbc -pbkdf2 -iter 600000 -in workive.dump.enc -out workive.dump`, then `pg_restore --clean --if-exists --no-owner -d "<target database URL>" workive.dump`.

Scheduled workflows run from the repository's default branch, so these two start once this work is merged into `main`.

## End-to-end tests

`web/e2e` holds Playwright tests that drive the real app: sign-in for every demo role, every menu page without errors, leave apply → approve, and a payroll month from draft to the employee's payslip. CI runs them against the Docker image with PostgreSQL. Locally, start the app with demo data and `RateLimits__SensitivePerMinute=500`, then:

```
cd web
E2E_BASE_URL=http://localhost:8080 E2E_PASSWORD=<Seed:DemoPassword> npm run e2e
```
