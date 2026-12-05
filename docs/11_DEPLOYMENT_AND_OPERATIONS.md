# Deployment and recovery

Conex360 runs as a Next.js Node server, an ASP.NET Core API, and a MySQL 8.4 database. Use one HTTPS reverse proxy for the app origin. Route `/api/` to the API and page requests to Next.js. The database and application services should listen on private networks.

## Production preparation

The repository supplies API and frontend Dockerfiles under [infrastructure/docker](../infrastructure/docker/). Build them from the repository root. Use a reviewed staging or production Compose configuration with the chosen domain, private networking, persistent storage, secrets, and restart policies. The local review Compose files use development-only authentication and database settings. Use the [backend environment example](../backend/.env.example) as the starting point for API settings.

- Set `ASPNETCORE_ENVIRONMENT=Production`, restrict `AllowedHosts`, configure `Authentication__AllowedOrigins__0` to the precise HTTPS origin, and set `Proxy__KnownProxies__0` to the actual trusted proxy address. Use secure cookies and forward the original HTTPS scheme from the proxy.
- Enable authentication and the database. Set `Database__ConnectionFile` to a protected runtime connection secret using `SSL Mode=VerifyFull` and the approved MySQL CA. Keep MySQL private. Use separate runtime, migration, and backup credentials.
- Persist `Storage__KeyDirectory` and `Storage__LogoDirectory` outside the containers. Logos and product images use private storage. Provide the Data Protection certificate and password via `Storage__CertificateFile` and `Storage__CertificatePasswordFile`. Back up key material securely.
- Enable organization, catalogue, inventory, stock operations, manufacturing, and POS only for a schema and runtime grants validated for the release. Keep private responses out of shared caches. Document the enabled features as part of release verification.

## Release and migration

1. Identify the exact revision and images. Build, run CI checks, test the images with staging HTTPS and persistent storage, and confirm the restore plan.
2. Rehearse the approved migrations on an isolated copy. Back up the target and confirm its database name and migration identity. The explicit command is `Conex360.Api.dll --admin-migrate --expected-database <approved-schema>` under the controlled tools configuration. Startup never runs migrations.
3. Apply the reviewed application grants for the release. The local grant scripts name the development schema. Review equivalent permissions for the production schema before applying them. MySQL DDL can commit independently. Stop and inspect the migration journal if an execution fails partway.
4. Deploy compatible API and frontend images. Check API `/health/live` and `/health/ready` and test sign-in, operator permissions, checkout, stock movements, and reconciliation. Complete client testing of the receipt printer and second monitor before launch.

The local migration journal records 0000–0015. The historical enterprise SQL under `database/reference` is only a reference. See [database notes](../database/README.md).

## Fresh local setup

The normal startup script reuses the installed stack. For an approved fresh Windows setup, first verify the target and volume names. The Workbench override expects both volumes to exist. From the repository root with Docker Desktop running:

```powershell
.\scripts\Initialize-AuthReviewSecrets.ps1
docker volume create conex360-auth-review_auth_review_mysql
docker volume create conex360-auth-review_auth_review_data
$localCompose = @('compose', '-p', 'conex360', '-f', 'infrastructure/compose.auth-review.yaml',
    '-f', 'infrastructure/compose.workbench.yaml', '--profile', 'database-approved', '--profile', 'runtime')
docker @localCompose up -d --wait mysql

dotnet restore backend/Conex360.sln --locked-mode
dotnet build backend/Conex360.sln --no-restore -c Release
docker @localCompose build tools
$apiDll = 'backend/src/Conex360.Api/bin/Release/net10.0/Conex360.Api.dll'
docker @localCompose run --rm --no-deps tools $apiDll --admin-validate-migrations
```

On the approved local target, run the migration separately and install the local runtime grants in order:

```powershell
docker @localCompose run --rm --no-deps tools $apiDll --admin-migrate --expected-database conex360_auth_review
if ($LASTEXITCODE) { throw 'Migration failed. Inspect the migration journal.' }
foreach ($module in 'runtime', 'organization', 'catalog', 'inventory', 'stock-operations', 'manufacturing', 'pos') {
    Get-Content "infrastructure/mysql/grant-$module.sh" -Raw | docker @localCompose exec -T mysql bash
    if ($LASTEXITCODE) { throw "Grant setup failed for $module." }
}
$env:CONEX360_REVIEW_STOCK_OPERATIONS_ENABLED = 'true'
$env:CONEX360_REVIEW_MANUFACTURING_ENABLED = 'true'
$env:CONEX360_REVIEW_POS_ENABLED = 'true'
docker @localCompose up -d --build --wait mysql api frontend proxy
.\scripts\Enable-WorkbenchAccess.ps1
```

For controlled first-business setup, mount a private JSON file containing `operationId` (UUID), `tenantCode`, `businessName`, `displayName`, `administratorEmail`, `administratorName`, `timezone`, `currencyCode`, `currencyMinorUnits`, `operatorReference`, and `reason`. Use the same tools command with `--admin-provision --input <mounted-path>`. The temporary password is entered privately at the masked prompt. The administrator must change it at first sign-in.

## Backup and recovery

Agree on retention, the acceptable data-loss window, and recovery time before launch. Back up MySQL, private app files, and Data Protection recovery material to encrypted off-host storage. Check backups for failures and rehearse restoration in isolation. Verify tenant access, stock balances, transit, manufacturing, sales receipts, and payments before service resumes. Revoke restored sessions and reconcile any business activity after the restored point.

Monitor readiness, disk space, backup age, and application errors. If a posting result is uncertain, check the original operation before retrying. Use a reviewed correction document for stock errors.
