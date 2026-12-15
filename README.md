# DiveHub Management Platform

DiveHub is a single-center scuba-diving operations and commerce platform. It combines a public Blazor website, customer and administrator portals, a .NET MAUI Android client, an ASP.NET Core API, and SQL Server persistence.

The repository targets .NET 10 and keeps the API, user interfaces, application contracts, domain model, and infrastructure in separate projects.

## Capabilities

- Public content for dive sites, activities, courses, instructors, and media
- Customer registration, authentication, reservations, status tracking, and notifications
- A personal Dive Logbook, separate from reservations, with owned CRUD, search, statistics, and shared Web/Android synchronization through the API
- Administrative content, boat, instructor, resource, and reservation management
- Product catalog, variants, attributes, collections, campaigns, cart, wishlist, addresses, checkout, orders, payments, shipments, reviews, support, and inventory
- Server-authoritative price calculation, idempotent checkout, atomic stock updates, stock movements, and optimistic concurrency
- Local media storage with size, type, signature, decode, dimension, and path validation
- Optional Firebase Cloud Messaging delivery
- MAUI Android customer and administrator flows with role-based navigation, secure token and cart-key storage, product filtering and pagination, order cancellation, and an independent Logbook
- Per-request bearer-session validation and Web cookie revalidation for password, security-stamp, account-status, and role changes

No real payment-provider integration is included. Payment verification is an administrative workflow; the test-confirm endpoint exists only in the explicit `Testing` environment.

## Architecture

```mermaid
flowchart LR
    Web[Blazor Web] --> API[ASP.NET Core API]
    Mobile[MAUI Android] --> API
    API --> Application[Application contracts]
    API --> Infrastructure[Infrastructure services]
    Infrastructure --> Domain[Domain model]
    Infrastructure --> SQL[(SQL Server)]
    Infrastructure --> Media[(Media volume)]
    Infrastructure -. optional .-> FCM[Firebase Cloud Messaging]
```

| Project | Responsibility |
| --- | --- |
| `DiveHub.Domain` | Entities, enums, and domain state |
| `DiveHub.Application` | Contracts, DTOs, and workflow interfaces |
| `DiveHub.Infrastructure` | EF Core, SQL Server, business services, media, and notifications |
| `DiveHub.Api` | Minimal API endpoints, Identity, authentication, and authorization |
| `DiveHub.Web` | Blazor public, customer, and admin user interfaces |
| `DiveHub.Mobile` | .NET MAUI Android customer and focused administrator workflows |
| `DiveHub.Tests` | 65 automated tests: SQLite regression coverage and opt-in SQL Server integration coverage |

## Prerequisites

- .NET SDK `10.0.405` (pinned by `global.json`)
- .NET/ASP.NET Core runtime `10.0.16`
- SQL Server with a certificate trusted by the application host
- Docker Engine with Compose for container builds and deployment preparation
- Android SDK and the MAUI Android workload only when building the mobile project

Restore local tools before using EF Core commands:

```powershell
dotnet tool restore
```

## Local development

Local settings and credentials are intentionally excluded from Git. Supply them with user secrets, protected environment variables, or untracked `appsettings.Development.json` files.

API example:

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:ConnectionStrings__DiveHub = 'Server=YOUR_SERVER;Database=DiveHubDev;Integrated Security=True;Encrypt=True;TrustServerCertificate=False;Persist Security Info=False'
$env:MediaStorage__Root = 'C:\DiveHubData\Media'
$env:DiveCenter__TimeZoneId = 'Asia/Nicosia'

dotnet restore .\src\DiveHub.Api\DiveHub.Api.csproj
dotnet run --project .\src\DiveHub.Api --no-launch-profile --urls http://localhost:5080
```

Web example in another terminal:

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:Api__BaseUrl = 'http://localhost:5080/'

dotnet restore .\src\DiveHub.Web\DiveHub.Web.csproj
dotnet run --project .\src\DiveHub.Web --no-launch-profile --urls http://localhost:5081
```

Useful local endpoints:

| Service | URL |
| --- | --- |
| Web | `http://localhost:5081` |
| Web health | `http://localhost:5081/health` |
| API | `http://localhost:5080` |
| API health | `http://localhost:5080/health` |
| Database health | `http://localhost:5080/health/db` |

The database health endpoint returns availability only; it does not expose connection details.

## Database lifecycle

Review the generated SQL and confirm the exact target before applying migrations. Never use an operational database for tests.

The current EF Core model contains 11 migrations and produces 45 application tables on SQL Server. The latest migration adds owned Dive Logbook records and the account-active session control; applying it to an operational database remains a separately approved release action.

```powershell
dotnet ef migrations script --idempotent `
  --project .\src\DiveHub.Infrastructure `
  --startup-project .\src\DiveHub.Api `
  --context DiveHubDbContext `
  --output .\TestResults\Runs\manual\migrations.sql

dotnet ef database update `
  --project .\src\DiveHub.Infrastructure `
  --startup-project .\src\DiveHub.Api `
  --context DiveHubDbContext
```

For `sqlcmd`, include `-I` so `QUOTED_IDENTIFIER` is enabled. Apply production migrations as a separately approved release step after a tested backup and restore plan. Roll back an unsuccessful release by stopping writes, restoring the verified pre-release backup, and redeploying the previous immutable images; do not improvise a destructive down-migration on live data.

Administrator bootstrap is explicit, Development-only, and intended for a newly approved development database. Production identity provisioning requires a separately approved operational procedure:

```powershell
$env:BootstrapAdmin__Email = Read-Host 'Admin email'
$securePassword = Read-Host 'Admin password' -AsSecureString
$env:BootstrapAdmin__Password = [System.Net.NetworkCredential]::new('', $securePassword).Password

dotnet run --project .\src\DiveHub.Api --no-build --no-launch-profile -- --seed-admin

Remove-Item Env:BootstrapAdmin__Password
Remove-Item Env:BootstrapAdmin__Email
```

No default administrator password is stored or seeded. For an approved administrator password recovery, use ASP.NET Core Identity's password-reset token and `UserManager.ResetPasswordAsync` flow against the explicitly verified target; never update `PasswordHash` directly with SQL.

## Tests

The default test run uses isolated in-memory SQLite databases. SQL Server tests are opt-in and create a unique `DiveHubSqlIt_*` database for each test, verify server/database ownership before mutation, and remove only the database they created. The current suite contains 65 tests: the default profile passes 49 SQLite and metadata tests and skips 16 SQL Server tests; the configured SQL Server profile runs all 65.

```powershell
dotnet test .\tests\DiveHub.Tests\DiveHub.Tests.csproj --configuration Release
```

To run the SQL Server suite, set both independent safety values. The expected server must equal `SERVERPROPERTY('ServerName')`; the connection must target `master`, use encryption, validate the certificate, and use either Windows authentication or dedicated CI credentials.

```powershell
$env:DIVEHUB_SQLSERVER_TEST_CONNECTION = 'Server=YOUR_ALIAS;Initial Catalog=master;Integrated Security=True;Encrypt=True;TrustServerCertificate=False;Persist Security Info=False'
$env:DIVEHUB_SQLSERVER_TEST_EXPECTED_SERVER = 'CANONICAL_HOST\INSTANCE'

dotnet test .\tests\DiveHub.Tests\DiveHub.Tests.csproj --configuration Release
```

When a verified SQL Server alias differs from the DNS name in the trusted server certificate, `HostNameInCertificate=TRUSTED_CERT_DNS_NAME` can be added to the test-only connection string. That value must match the certificate subject or SAN and does not replace canonical server verification. Keep `Encrypt=True` and `TrustServerCertificate=False`; never bypass name or chain validation to make a test connect.

If either value is absent or unsafe, SQL Server tests skip rather than falling back to an application connection. Test artifacts belong under `TestResults/Runs/<run-id>` and are ignored by Git.

## Android

The tracked mobile configuration defaults to local USB development. A Release build refuses to start unless `ApiMode` is `Production` and `ProductionBaseUrl` is an absolute HTTPS URL. Tokens and anonymous cart keys use platform secure storage; Android backup is disabled.

The customer mobile experience keeps planned reservations and completed personal dives separate: Bookings remains a primary destination and Logbook is available from More. The customer store supports catalog filters, search, variants, cart, wishlist, checkout, orders, cancellation, payments, shipping, reviews, and support. Decimal form values use the active culture, including comma separators in `tr-TR`. Transport failures render a controlled connection message instead of terminating the app.

Administrator navigation provides the dashboard, reservation approval/rejection/cancellation, activity management, and commerce overview suited to a phone layout. Full back-office management for dive sites, instructors, boats, product catalog, inventory, campaigns, payment/shipping administration, reviews, and support remains Web/API-only. Availability of a screen does not imply that a real payment provider or production push configuration exists.

For a physical device connected to the local Debug API, keep the Debug build installed and reverse the tracked USB port without changing the production URL:

```powershell
adb reverse tcp:5098 tcp:5080
dotnet build .\src\DiveHub.Mobile\DiveHub.Mobile.csproj -f net10.0-android --configuration Debug `
  -p:EnableFirebaseMessaging=false `
  -p:EmbedAssembliesIntoApk=true

adb install --no-incremental -r `
  .\src\DiveHub.Mobile\bin\Debug\net10.0-android\com.divehub.mobile-Signed.apk
```

`-r` updates the package without clearing application data. Embedding assemblies is required when installing the APK directly; otherwise a Debug package may depend on Fast Deployment files produced by tooling rather than contain the current managed code.

```powershell
dotnet workload restore .\src\DiveHub.Mobile\DiveHub.Mobile.csproj
dotnet build .\src\DiveHub.Mobile\DiveHub.Mobile.csproj -f net10.0-android --configuration Release `
  -p:EnableFirebaseMessaging=false `
  -p:RunAOTCompilation=true `
  -p:AndroidEnableProfiledAot=true `
  -p:EnableLLVM=true
```

Firebase is disabled by default. Enabling it requires an untracked `src\DiveHub.Mobile\google-services.json`:

```powershell
dotnet build .\src\DiveHub.Mobile\DiveHub.Mobile.csproj --configuration Release -p:EnableFirebaseMessaging=true
```

## Production configuration

Production startup fails closed when required security settings are missing or unsafe.

API requirements:

- `AllowedHosts`: explicit public API host names plus `127.0.0.1` for the container health probe; wildcard entries are rejected
- `ConnectionStrings__DiveHub`: non-system database, application-scoped account, `Encrypt=True`, `TrustServerCertificate=False`, and `Persist Security Info=False`
- `MediaStorage__Root`: absolute writable persistent-volume path
- `DataProtection__KeysPath`: absolute writable persistent-volume path
- `ReverseProxy__Enabled=true` and exact `ReverseProxy__KnownProxies__N` IP values when a proxy is used

Web requirements:

- `AllowedHosts`: explicit public Web host names plus `127.0.0.1` for the container health probe
- `Api__BaseUrl`: public HTTPS API base URL
- `DataProtection__KeysPath`: absolute writable persistent-volume path
- The same exact reverse-proxy trust configuration

Persist Data Protection keys across container replacement. Protect the key volumes and database backup together; losing keys invalidates sessions/tokens and can make protected data unreadable. Do not expose SQL Server or container management ports publicly.

Optional server-side FCM settings are `PushNotifications__Enabled`, `PushNotifications__ProjectId`, and `PushNotifications__ServiceAccountJsonPath`. Mount the service-account JSON as a read-only Docker/Portainer secret and keep it outside the repository and environment-variable values.

## Containers and Portainer preparation

Copy the example and replace placeholders through Portainer secrets or protected environment variables. The example is not a deployable secret file.

```powershell
Copy-Item .\deploy\.env.example .\.env
docker compose config
docker compose build --pull
docker compose up -d
```

The Compose definition:

- builds separate non-root API and Web images;
- publishes ports on loopback only for a host reverse proxy;
- uses read-only root filesystems, dropped capabilities, resource limits, and persistent media/key volumes;
- does not create or expose a database;
- does not deploy, configure Tailscale/Funnel, or publish images.

Before a real deployment, set the reverse-proxy source IP to the address observed by the containers, terminate TLS at the trusted proxy, preserve the forwarded scheme, add the FCM secret mount if enabled, verify backup/restore, and run the health and smoke checks in the target environment.

## Continuous integration

`.github/workflows/ci.yml` is preparation only; no workflow was pushed or run by this repository change. It has least-privilege read permissions and no deployment job.

Normal push and pull-request jobs perform:

- audited restore, analyzer-enabled Release builds, SQLite tests, EF model/migration consistency, and API/Web publish;
- full-history Gitleaks scanning;
- API/Web container builds without pushing and Trivy high/critical vulnerability scans.

SQL Server integration and Android builds are manual workflow inputs. SQL tests require a specifically labelled self-hosted Windows runner plus protected connection and expected-server secrets. CI artifacts are retained for 14 days.

## Security model and operational limits

- ASP.NET Core Identity bearer authentication protects the API; the Web portal uses server-side cookies.
- Authenticated bearer requests validate the current account-active flag, security stamp, and complete role set. The Web cookie periodically reuses the API profile check, so password resets/changes, deactivation, role removal, and security-stamp changes revoke existing sessions instead of waiting for the original eight-hour lifetime.
- Customer and administrator endpoint groups enforce role policies, and data services re-check ownership.
- Prices, discounts, inventory, and order totals are calculated by the server.
- Checkout uses idempotency keys and transactional/atomic inventory changes.
- Security headers, HSTS in production, strict host filtering, and bounded reverse-proxy trust are configured by the applications.
- TLS validation must not be disabled to work around certificate problems.
- The repository does not contain production secrets, operational data, deployment credentials, or real payment credentials.

Security scanners and automated tests provide evidence, not a compliance certification. Public exposure remains a separately approved operational action requiring target-environment verification, monitoring, backups, incident procedures, and resolution of applicable critical/high findings.

## License and status

The project is under active development. No license file is currently included; obtain the owner's permission before redistribution or commercial use.
