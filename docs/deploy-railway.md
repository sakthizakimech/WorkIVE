# Deploying to Railway

The result is three services in one Railway project:

| Service | Source | Notes |
|---|---|---|
| `sqlserver` | Docker image `mcr.microsoft.com/mssql/server:2022-latest` | Needs a volume and at least 2 GB RAM |
| `Redis` | Railway's Redis template | Cache, data-protection keys, SignalR backplane |
| `app` | This GitHub repository (`Dockerfile`, configured by `railway.toml`) | API + PWA, public HTTPS domain |

Railway has no managed SQL Server, so SQL Server runs as a container with a persistent volume. That suits demos and pilots. For production data, use Azure SQL or another managed SQL Server and point `ConnectionStrings__Default` at it.

## 1. Create the project and SQL Server

1. In Railway, create a **New Project → Empty project**.
2. Add a service: **+ Create → Docker Image** → `mcr.microsoft.com/mssql/server:2022-latest`. Rename the service to **`sqlserver`**.
3. On `sqlserver`, add a **Volume** mounted at `/var/opt/mssql`.
4. On `sqlserver` → **Variables**, add:

   | Variable | Value |
   |---|---|
   | `ACCEPT_EULA` | `Y` |
   | `MSSQL_SA_PASSWORD` | A strong password: 12+ characters, mixed case, digits, a symbol. `${{secret(24)}}` is not enough on its own because SQL Server requires a symbol, so append one, e.g. `${{secret(24)}}!a1` |
   | `MSSQL_PID` | `Express` (free, 10 GB per database). Use `Developer` only for non-production |
   | `RAILWAY_RUN_UID` | `0`. Railway volumes are owned by root, and SQL Server cannot write to them as its default user |

5. Deploy it. The logs should end with `SQL Server is now ready for client connections`.

## 2. Add Redis

**+ Create → Database → Redis.** Keep the service name **`Redis`**; the references below use it.

## 3. Add the app

1. **+ Create → GitHub Repo** → choose this repository. Under **Settings → Source**, pick the branch to deploy. Railway finds `railway.toml` and builds the `Dockerfile`.
2. Rename the service to **`app`**.
3. **Settings → Networking → Generate Domain.** You get `https://<something>.up.railway.app`; this is your host.
4. Add a **Volume** at `/app/data/files` for uploaded documents and generated PDFs.
5. **Variables.** Use **Raw Editor** and paste the block below. Replace the two values marked `GENERATE`:

```
ConnectionStrings__Default=Server=${{sqlserver.RAILWAY_PRIVATE_DOMAIN}},1433;Database=WorkiveHcm;User Id=sa;Password=${{sqlserver.MSSQL_SA_PASSWORD}};TrustServerCertificate=True;Encrypt=True
Redis__Configuration=${{Redis.REDISHOST}}:${{Redis.REDISPORT}},password=${{Redis.REDISPASSWORD}},abortConnect=false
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

| Value | How to fill it |
|---|---|
| `Encryption__Key` | Base64 of exactly 32 random bytes. Run `openssl rand -base64 32`, or in PowerShell `[Convert]::ToBase64String((1..32 \| % {Get-Random -Max 256}))`. **Store a copy safely.** If it is lost, encrypted fields (IDs, bank details, salaries) cannot be read |
| `Seed__DemoPassword` | Password for every demo user, 10+ characters with upper and lower case and a digit. Don't leave the well-known development password on a public URL |
| `Platform__AdminEmail` | Your own e-mail. To read the generated password: Variables → click the eye icon. You must change it at first sign-in |

Why some of these matter:

- `App__BaseDomains` is set to the full Railway host, so that host is not mistaken for a tenant sub-domain. Users type the organization (for example `demo`) on the sign-in page.
- `RAILWAY_RUN_UID=0` lets the app write to its volume.
- `Payments__AllowDevelopmentGateway=true` lets the app start without Stripe; plan changes then succeed without charging. For real billing, set `Payments__Stripe__SecretKey` and `Payments__Stripe__WebhookSecret` and remove this line.

6. Deploy. The first start creates the database, applies migrations and seeds the demo tenant, which can take a few minutes. The deployment turns healthy when `/health/live` answers.

## 4. Sign in

Open `https://<your-app>.up.railway.app`:

- **Demo tenant.** Organization `demo`, user `admin@demo-hcm.example`, password = your `Seed__DemoPassword`. Other demo users are listed in [operations.md](operations.md#demo-tenant).
- **Platform admin.** Leave the organization empty and use `Platform__AdminEmail` / `Platform__AdminPassword`.
- **New organizations** can sign up from the public sign-up page.

After the first successful start, you can remove `Platform__AdminPassword`. Once you no longer want demo data on new databases, set `Seed__Demo=false`.

## Optional

- **E-mail.** Set `Smtp__Host`, `Smtp__Port`, `Smtp__UserName`, `Smtp__Password`, `Smtp__From`. Without these, e-mails are only written to the logs.
- **Custom domain with a sub-domain per tenant.** Add `app.yourdomain.com` and `*.app.yourdomain.com` as custom domains on `app`, create the DNS records Railway shows, and set `App__BaseDomains=app.yourdomain.com` and `App__PublicUrl=https://app.yourdomain.com`. Then `acme.app.yourdomain.com` opens the `acme` organization directly.
- **Observability.** Set `OTEL_EXPORTER_OTLP_ENDPOINT` to send traces and metrics to your collector.

## Troubleshooting

| Symptom | Fix |
|---|---|
| `sqlserver` exits with "permission denied" on `/var/opt/mssql` | `RAILWAY_RUN_UID=0` is missing on `sqlserver` |
| `sqlserver` exits immediately mentioning the password | `MSSQL_SA_PASSWORD` does not meet SQL Server's complexity rules |
| `sqlserver` is killed or restarts under load | Give it at least 2 GB of memory (Settings → Resources) |
| App logs show `A network-related or instance-specific error` | Check that the service is named exactly `sqlserver` and is running. If your project uses legacy IPv6-only private networking, enable IPv4 in the project's networking settings, or use the `sqlserver` service's TCP proxy host and port in the connection string |
| App fails with `Encryption key ... must be 32 bytes` | `Encryption__Key` isn't base64 of 32 bytes; regenerate it with the command above. Change it only before any real data exists |
| App fails with `Payments:Stripe:SecretKey must be configured` | Add `Payments__AllowDevelopmentGateway=true`, or set the Stripe keys |
| Signed-in users get `tenant_mismatch` | `App__BaseDomains` must equal the public host, or your custom base domain |
