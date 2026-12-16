# WorkIVE HCM

A multi-tenant SaaS human capital management platform for organisations operating in the UAE, India and beyond. It is bilingual (English and Arabic, with full RTL), installable as a PWA, and configurable per tenant without code.

| | |
|---|---|
| **Backend** | .NET 10 · ASP.NET Core minimal APIs · EF Core 10 (SQL Server or PostgreSQL) + Dapper · MediatR (CQRS) · FluentValidation · Mapster · ASP.NET Identity + JWT · Hangfire · SignalR · Redis · Serilog · OpenTelemetry · QuestPDF · ClosedXML |
| **Frontend** | Vue 3 · TypeScript · Vite · Pinia · PrimeVue 4 · Tailwind CSS 4 · vue-i18n · Workbox PWA |
| **Architecture** | Domain-driven design in four layers: `HCM.Domain` → `HCM.Application` → `HCM.Infrastructure` → `HCM.API` |
| **Delivery** | One Docker image (API + PWA), docker-compose stack, GitHub Actions CI |

## Features

- **Employee self-service.** Profile and change requests, payslips, leave, attendance punch (geofenced, selfie, works offline), timesheets, letters, assets, service requests, documents, privacy requests.
- **Core HR.** Legal entities, branches, departments, teams, positions, grades, cost centres, org chart. Employee records with contracts, salary history, bank accounts, dependents and documents. Lifecycle: onboarding checklists, probation, transfer, promotion, termination. Custom fields, bulk import and export, document-expiry alerts.
- **Leave.** Leave types and policies per entity and grade; accrual, carry-forward, expiry and encashment from a ledger; holidays per country; team calendar. UAE and India statutory leave is seeded.
- **Attendance.** Shifts (including night shifts), rosters, biometric and mobile punches, daily processing (late, absent, overtime), regularisation, timesheets, a daily register.
- **Payroll.** Pay components and structures, monthly, off-cycle and final-settlement runs, approvals, lock and publish, payslip PDFs, loans, adjustments. Bank files per country: UAE WPS/SIF, India NEFT, UK BACS, US NACHA (ACH), Saudi WPS (Mudad) and Singapore GIRO. Monthly statutory returns from an approved run: India EPF ECR, ESI, professional tax and TDS; Saudi GOSI; Singapore CPF and SDL; UK FPS data; US payroll tax summary; UAE GPSSA. Year-end statements from locked payroll: Form 16 (India), P60 (UK), W-2 (US), IR8A (Singapore) and salary certificates (UAE, Saudi Arabia), downloadable by employees. Salary arrears for backdated raises, paid as retro adjustments. Employee tax profiles: UK tax codes and student loans, US W-4, India old or new regime with investment declarations verified by payroll. Country rules for the UAE, Saudi Arabia, India, the UK, Singapore and the US.
- **Assets.** Register, categories, assignment and return with signatures, maintenance, requests, disposal.
- **Workflow.** Configurable approval chains with conditions, parallel lanes, SLAs and escalation, delegation, return for changes. Used by leave, regularisation, loans, payroll, assets, letters, change requests and service requests.
- **Analytics.** Role-based dashboards with customisable widgets, a report builder (datasets, filters, grouping, calculated fields, pivot), 60+ standard reports, Excel, CSV and PDF export, scheduled e-mail subscriptions.
- **Administration.** Users and groups with data scopes and field masking, API keys, audit log, security policy, 2FA and SSO. Menus, form layouts, lookups, number sequences, business rules, notification and document templates, branding, translations, configuration packages, webhooks.
- **SaaS platform.** Self-service sign-up, plans and modules, Stripe billing with invoices and dunning, tenant administration and metrics for platform admins. GDPR consent, data-subject requests and retention.

## Quick start (Docker)

```bash
cp .env.example .env          # set the CHANGE-ME values
docker compose up --build
```

Open http://localhost:8080 and sign in with organization `demo`, user `admin@demo-hcm.example`, password `Demo@Workive2026`. A second demo organization, `mnc` (user `admin@mnc-hcm.example`), is a multinational across the UAE, Saudi Arabia, India, the UK, Singapore and the US. More demo users are listed in [docs/operations.md](docs/operations.md#demo-tenant).

## Development

```bash
# API (needs SQL Server or PostgreSQL; see docs/operations.md)
cd src/HCM.API
ConnectionStrings__Default="Server=localhost,1433;Database=WorkiveHcm;User Id=sa;Password=<password>;TrustServerCertificate=True" dotnet run

# Web
cd web && npm ci && npm run dev            # http://localhost:5173
```

API reference: http://localhost:5224/scalar

## Tests

```bash
dotnet test HCM.sln        # domain, application and integration tests (integration tests need Docker)
cd web && npm test         # web unit and contract tests
```

## Documentation

| Document | Contents |
|---|---|
| [docs/architecture.md](docs/architecture.md) | Layers, request pipeline, multi-tenancy, security, events and jobs, reporting, frontend |
| [docs/data-model.md](docs/data-model.md) | Entity-relationship diagrams per bounded context, conventions, migrations |
| [docs/permissions.md](docs/permissions.md) | How access is decided, default groups and the full permission matrix |
| [docs/operations.md](docs/operations.md) | Local setup, demo data, configuration reference, Docker, production checklist, tests and CI |
| [docs/deploy-railway.md](docs/deploy-railway.md) | Step-by-step deployment to Railway (PostgreSQL and the app) |

## Notes

- **PrimeVue is pinned to 4.x (MIT).** PrimeVue 5 moved to a commercial licence, so the UI stays on the 4.5 line.
- **Payments.** Without Stripe keys, the API refuses to start outside development unless `Payments:AllowDevelopmentGateway=true`. In that mode payments succeed immediately and nothing is charged. The compose file enables it for demos.
- **Platform admin.** The first super administrator is created from `Platform:AdminEmail` / `Platform:AdminPassword` and signs in with the organization field left empty.
