# Architecture

WorkIVE HCM is a multi-tenant SaaS human capital management platform: a .NET 10 API and a Vue 3 PWA, shipped as one container.

```mermaid
flowchart LR
  subgraph Client
    PWA["Vue 3 PWA<br/>(Pinia, PrimeVue, vue-i18n)"]
  end
  subgraph Host["HCM.API container"]
    API["Minimal API /api/v1<br/>auth, rate limits, problem details"]
    HUB["SignalR /hubs/notifications"]
    JOBS["Hangfire server<br/>recurring + background jobs"]
    APP["HCM.Application<br/>MediatR CQRS"]
    DOM["HCM.Domain<br/>aggregates, rules, events"]
    INF["HCM.Infrastructure<br/>EF Core, Dapper, Identity, adapters"]
  end
  SQL[(SQL Server or PostgreSQL)]
  REDIS[(Redis<br/>cache · SignalR backplane)]
  FILES[(Local disk / S3)]
  EXT["Stripe · SMTP · Twilio · Web Push · webhook subscribers"]

  PWA -- "HTTPS + JWT" --> API
  PWA -- WebSocket --> HUB
  API --> APP --> DOM
  APP --> INF
  JOBS --> APP
  INF --> SQL & REDIS & FILES & EXT
```

## Layers

| Project | Depends on | Holds |
|---|---|---|
| `HCM.Domain` | nothing | Entities and aggregates per bounded context (Organization, Employees, Leave, Attendance, Payroll, Assets, Workflow, Requests, Reporting, Dashboards, Configuration, Security, Tenancy, Privacy, Notifications, Audit, Files, Integration). Business rules (`Rule.Ensure`, `DomainException`), value objects (`Money`, `Address`, `LocalizedText`), domain events, and the pure calculators: leave day counting, the country payroll rules (UAE gratuity and GPSSA pension, India slab tax with marginal relief, PF/ESI, gratuity) and the workflow state machine. |
| `HCM.Application` | Domain | One file per feature area under `Features/`, holding commands, queries, validators and handlers. Abstractions for everything external (`IReadStore`, `IIdentityService`, `IFileStorage`, `IBackgroundJobs`…). Pipeline behaviours, the rule/expression evaluator, the report engine and its datasets, and the recurring-job definitions. |
| `HCM.Infrastructure` | Application | `HcmDbContext` and EF configurations, the unit of work (audit, outbox, domain-event dispatch), ASP.NET Identity and JWT, field encryption, caching, file storage, e-mail/SMS/WhatsApp/push senders, Stripe, webhooks, Hangfire, PDF (QuestPDF) and Excel (ClosedXML) generation, and seeding. |
| `HCM.API` | Application, Infrastructure | Composition root, tenant resolution, authentication schemes (JWT, API key), rate limiting, exception → problem-details mapping, route table, SignalR hub, OpenAPI and Scalar, health checks, and static hosting of the built PWA. |

Cross-aggregate references are IDs only. Physical foreign keys exist only inside an aggregate (for example `Payslips → PayrollRuns`, `WorkflowTasks → WorkflowInstances`). See [data-model.md](data-model.md).

## Request pipeline

Every endpoint binds one route to one MediatR request (`Routes.cs`). A request then passes through these behaviours, in order:

1. **Logging.** Duration and outcome go to Serilog and OpenTelemetry.
2. **Tenant.** A tenant-scoped request fails unless a tenant has been resolved. `[PlatformOnly]` requests require a platform admin.
3. **Authorization.** The user must hold the permissions named in `[RequirePermission]`; see [permissions.md](permissions.md).
4. **Feature gate.** The tenant's plan must include the module named in `[RequireModule]`.
5. **Validation.** FluentValidation validators run; failures become `400 validation_failed` with an `errors` map.
6. **Transaction.** Commands run in a database transaction; queries do not.

Errors are RFC 7807 problem details with a machine-readable `code` extension. Status codes are:
- `400`: validation failures (`validation_failed`)
- `401`: not signed in
- `403`: forbidden
- `404`: not found
- `409`: conflicts, including `concurrency_conflict`
- `422`: business-rule violations, carrying the domain's own code (for example `insufficient_balance` or `employees_required`)

The web client translates the codes through `errors.*`.

## Multi-tenancy

- **One database, shared schema.** Every tenant-owned table has a `TenantId`. `HcmDbContext` adds a global query filter on every entity: tenant equality plus soft delete (`IsDeleted`). Reference data that tenants may override (menus, report definitions, notification templates, lookups) uses a nullable `TenantId`, so the platform default and the tenant's own rows are both visible.
- **Tenant resolution** (`TenantResolution.cs`) uses the `X-Tenant` header first, then the sub-domain under `App:BaseDomains`. The tenant in the JWT must match the resolved tenant; a token replayed against another tenant's header is rejected.
- **Provisioning.** Self-service sign-up (`/public/signup`) creates the tenant, a trial subscription and the first tenant admin. `TenantProvisioner` then seeds the default groups, number sequences, lookups, request types, letter templates, asset categories, workflows, leave types and shifts. Adding a legal entity in a new country seeds that country's statutory leave, public holidays and pay components.
- **Lifecycle.** Platform admins can suspend, reactivate, cancel or extend the trial of a tenant. The daily `billing` job moves overdue subscriptions to past-due and then suspended.

## Security

- **Sign-in.** ASP.NET Identity sign-in produces a short-lived JWT access token plus a rotating refresh token in the `hcm_rt` HttpOnly cookie. Reusing a refresh token revokes its whole family. Also supported: TOTP two-factor with recovery codes, external sign-in with Google or Microsoft ID tokens (`Auth:Google:ClientId`, `Auth:Microsoft:ClientId`), and a per-tenant password and lockout policy. Users with several tenants pick one at sign-in or switch tenants later.
- **API keys** (`X-Api-Key`) are stored hashed and carry their own scopes.
- **Data protection.** Sensitive columns (national IDs, bank accounts, salary amounts) are encrypted with AES-GCM under rotating keys (`Encryption:Keys:{id}`, or a single `Encryption:Key`). Field masking and data scopes are applied in the application layer.
- **Auditing.** The unit of work writes an `AuditLogs` row for every insert, update and delete, with changed values (sensitive properties written as `***`), the user and the correlation ID. Sign-ins are recorded in `LoginHistory`.
- **Concurrency.** Every table has a `RowVersion`. Conflicting updates return `409 concurrency_conflict`.
- **Rate limits** cover sign-in and other sensitive endpoints per IP, plus burst and per-second limits per client (`RateLimits:*`).
- **Privacy (GDPR).** Consent records, data-subject requests (export of the person's data as a JSON file; erasure anonymises the employee record), and per-entity retention periods enforced by the nightly `data-retention` job.

## Events, jobs and integrations

- **Domain events** are raised by aggregates. On `SaveChanges` they are written to `OutboxMessages` in the same transaction, then dispatched in-process as MediatR notifications. Handlers send notifications, start workflows, update ledgers and so on. Dispatch loops until no new events appear.
- **The outbox processor** runs every minute. It delivers integration events to tenant webhook subscriptions, signed with `X-HCM-Signature: t={unix},v1={hex HMAC-SHA256(secret, "{t}.{body}")}`, and retries a message up to 10 times. Deliveries are logged in `WebhookDeliveries`.
- **Notifications** combine in-app records (pushed live over SignalR), e-mail (SMTP), SMS and WhatsApp (Twilio) and Web Push (VAPID). Content comes from per-tenant, per-language templates (`NotificationTemplates`).
- **Hangfire** runs with database storage (SQL Server, or PostgreSQL in schema `jobs`) in production and in-memory storage in development. Its dashboard is at `/jobs` for platform admins. Recurring jobs, all run once per tenant:

  | Job | Schedule (UTC) | Purpose |
  |---|---|---|
  | `workflow-sla` | every 15 min | Reminders and escalation for overdue approval tasks |
  | `attendance-daily` | hourly at :15 | Closes yesterday's attendance (absent / late / overtime) in each tenant's time zone |
  | `document-expiry` | 05:00 daily | Warns about expiring passports, visas, contracts and other documents |
  | `leave-accrual` | 00:30 on the 1st | Monthly leave accrual |
  | `leave-carry-forward` | 01:00 on 1 January | Year-end carry-forward |
  | `leave-carry-expiry` | 01:45 daily | Expires carried-forward balances |
  | `data-retention` | 03:00 daily | GDPR retention purge |
  | `billing` | 04:00 daily | Renewals, invoices and dunning |
  | `outbox` | every minute | Webhook delivery |

## Reads and reporting

Commands load aggregates through EF Core. Lists and dashboards go through `IReadStore`: no-tracking EF queries with the tenant filter, data scope and masking applied. The report builder compiles a report definition (a dataset, columns, filters, grouping, sorting and calculated fields) to parameterised SQL over whitelisted dataset views and runs it with Dapper. Results can be exported to Excel, CSV or PDF, and subscriptions e-mail them on a schedule. More than 60 standard reports are seeded as definitions.

## Configuration without code

Tenant admins can change, without a deployment:
- menus (order, labels, visibility)
- form layouts and custom fields
- lookup lists
- number sequences
- business rules: expressions evaluated by `ExpressionEvaluator` for validation, defaulting and workflow conditions
- workflow definitions (sequential and parallel steps, conditions, SLAs, delegation)
- notification and document templates
- branding (logo, colours)
- UI translations for English and Arabic

The full configuration can be exported and imported as a package between tenants.

## Frontend

The `web/` app is Vue 3 + TypeScript + Vite, with Pinia stores, PrimeVue 4 (Aura theme) and Tailwind CSS 4.
- The menu, permissions and enabled modules come from `/me`. The router hides screens the user may not use.
- Generic `ResourcePage` / `DynamicForm` components render most admin screens from metadata.
- i18n: English and Arabic (≈2,000 keys each, checked for parity in a test). RTL layout switches with the language. The `X-Culture` header makes the API answer in the same language. Tenant translation overrides are merged at runtime.
- The PWA has an installable manifest and a Workbox service worker. Attendance punches are queued offline and replayed when back online. Web Push notifications are supported.
- Real-time notifications arrive over SignalR.
