# Deploying to Railway

The result is two services in one Railway project, plus optional Redis:

| Service | Source | Notes |
|---|---|---|
| `Postgres` | Railway's PostgreSQL database | Managed, with a volume and backups; fits the Trial and Hobby plans |
| `app` | This GitHub repository (`Dockerfile`, configured by `railway.toml`) | API + PWA, public HTTPS domain |
| `Redis` (optional) | Railway's Redis template | Shared cache, data-protection keys and SignalR backplane. Needed only with more than one app replica |

The app also runs on SQL Server; see [Using SQL Server instead](#using-sql-server-instead).

## 1. Create the project and PostgreSQL

1. In Railway, create a **New Project → Empty project**.
2. **+ Create → Database → PostgreSQL.** Keep the service name **`Postgres`**; the references below use it.

The app creates its tables (and the `citext` extension) on first start, so nothing else is needed.

## 2. Add the app

1. **+ Create → GitHub Repo** → choose this repository. Under **Settings → Source**, pick the branch to deploy. Railway finds `railway.toml` and builds the `Dockerfile`.
2. Rename the service to **`app`**.
3. **Settings → Networking → Generate Domain** with port `8080`. You get `https://<something>.up.railway.app`; this is your host.
4. Add a **Volume** at `/app/data/files` for uploaded documents and generated PDFs.
5. **Variables.** Use **Raw Editor** and paste the block below. Replace the two values marked `GENERATE`:

```
ConnectionStrings__Default=${{Postgres.DATABASE_URL}}
Database__Provider=PostgreSql
Jwt__SigningKey=${{secret(64)}}
Encryption__Key=GENERATE
App__PublicUrl=https://${{RAILWAY_PUBLIC_DOMAIN}}
App__BaseDomains=${{RAILWAY_PUBLIC_DOMAIN}}
App__ProxyHops=1
RAILWAY_RUN_UID=0
Seed__Demo=true
Seed__DemoPassword=GENERATE
Payments__AllowDevelopmentGateway=true
Platform__AdminEmail=you@example.com
Platform__AdminPassword=${{secret(20)}}Aa1!
```

`DATABASE_URL` is a `postgresql://` URL over Railway's private network; the app converts it to a connection string. With Redis, also add `Redis__Configuration=${{Redis.REDISHOST}}:${{Redis.REDISPORT}},password=${{Redis.REDISPASSWORD}},abortConnect=false`.

| Value | How to fill it |
|---|---|
| `Encryption__Key` | Base64 of exactly 32 random bytes. Run `openssl rand -base64 32`, or in PowerShell `[Convert]::ToBase64String((1..32 \| % {Get-Random -Max 256}))`. **Store a copy safely.** If it is lost, encrypted fields (IDs, bank details, salaries) cannot be read |
| `Seed__DemoPassword` | Password for every demo user, 10+ characters with upper and lower case and a digit. Don't leave the well-known development password on a public URL |
| `Platform__AdminEmail` | Your own e-mail. To read the generated password: Variables → click the eye icon. You must change it at first sign-in |

Why some of these matter:

- `App__BaseDomains` is set to the full Railway host, so that host is not mistaken for a tenant sub-domain. Users type the organization (for example `demo`) on the sign-in page.
- `RAILWAY_RUN_UID=0` lets the app write to its volume.
- `Payments__AllowDevelopmentGateway=true` lets the app start without Stripe; plan changes then succeed without charging. For real billing, set `Payments__Stripe__SecretKey` and `Payments__Stripe__WebhookSecret` and remove this line.

6. Deploy. The first start creates the tables, applies migrations and seeds the demo tenant, which can take a few minutes. The deployment turns healthy when `/health/live` answers.

## 3. Sign in

Open `https://<your-app>.up.railway.app`:

- **Demo tenant.** Organization `demo`, user `admin@demo-hcm.example`, password = your `Seed__DemoPassword`. Other demo users are listed in [operations.md](operations.md#demo-tenant).
- **Platform admin.** Leave the organization empty and use `Platform__AdminEmail` / `Platform__AdminPassword`.
- **New organizations** can sign up from the public sign-up page.

After the first successful start, you can remove `Platform__AdminPassword`. Once you no longer want demo data on new databases, set `Seed__Demo=false`.

## Optional

- **E-mail.** Set `Smtp__Host`, `Smtp__Port`, `Smtp__UserName`, `Smtp__Password`, `Smtp__From`. Without these, e-mails are only written to the logs.
- **Custom domain with a sub-domain per tenant.** Add `app.yourdomain.com` and `*.app.yourdomain.com` as custom domains on `app`, create the DNS records Railway shows, and set `App__BaseDomains=app.yourdomain.com` and `App__PublicUrl=https://app.yourdomain.com`. Then `acme.app.yourdomain.com` opens the `acme` organization directly.
- **Observability.** Set `OTEL_EXPORTER_OTLP_ENDPOINT` to send traces and metrics to your collector.

## Using SQL Server instead

Railway has no managed SQL Server, but it can run the `mcr.microsoft.com/mssql/server:2022-latest` image as a service. It needs at least 2 GB of memory and a volume larger than the Trial plan's 500 MB, so use the Hobby plan or above.

1. **+ Create → Docker Image** → `mcr.microsoft.com/mssql/server:2022-latest`, named **`sqlserver`**, with a volume at `/var/opt/mssql`.
2. Its variables: `ACCEPT_EULA=Y`, `MSSQL_PID=Express`, `RAILWAY_RUN_UID=0` (Railway volumes are owned by root), and `MSSQL_SA_PASSWORD` set to 12+ characters with mixed case, digits and a symbol, e.g. `${{secret(24)}}!a1`.
3. On `app`, replace the two database lines with:

```
ConnectionStrings__Default=Server=${{sqlserver.RAILWAY_PRIVATE_DOMAIN}},1433;Database=WorkiveHcm;User Id=sa;Password=${{sqlserver.MSSQL_SA_PASSWORD}};TrustServerCertificate=True;Encrypt=True
Database__Provider=SqlServer
```

If `sqlserver` logs `No space left on device` or keeps restarting, the plan's volume or memory is too small.

## Troubleshooting

| Symptom | Fix |
|---|---|
| App logs show `Failed to connect` or `Name or service not known` | Check that the database service is named exactly `Postgres` (the reference is `${{Postgres.DATABASE_URL}}`) and is running |
| App logs show `permission denied to create extension "citext"` | The database user must be allowed to create extensions; Railway's default `postgres` user is. On other hosts, run `CREATE EXTENSION citext;` once as an administrator |
| App fails with `Encryption key ... must be 32 bytes` | `Encryption__Key` isn't base64 of 32 bytes; regenerate it with the command above. Change it only before any real data exists |
| App fails with `Payments:Stripe:SecretKey must be configured` | Add `Payments__AllowDevelopmentGateway=true`, or set the Stripe keys |
| Signed-in users get `tenant_mismatch` | `App__BaseDomains` must equal the public host, or your custom base domain |
