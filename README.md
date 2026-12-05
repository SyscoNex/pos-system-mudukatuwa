# Conex360

Conex360 is an online point of sale and inventory application for small manufacturers. It supports outlet and warehouse management, product catalogues, stock receipts and transfers, manufacturing, cash and manual payments, returns and refunds, a paired customer display, and operational reports. Administrator, Staff, and Cashier access is scoped to the business and assigned outlets.

The frontend is a Next.js application. The ASP.NET Core API owns business rules and database access. MySQL 8.4 stores application data.

## Run locally

On Windows, open Docker Desktop and run the following from the repository root. This starts the **existing** local `conex360` project and reuses its data.

```powershell
.\scripts\Local-Conex360.ps1
```

Open [Conex360](http://127.0.0.1:3602/login). Use `-Action Stop` to stop the stack or `-Action Status` to see its containers. To start MySQL alone, use `-DatabaseOnly`. The [Workbench guide](docs/LOCAL_MYSQL_WORKBENCH.md) covers localhost port 3307 and read-only access.

For a fresh local installation, follow the setup section of the [deployment guide](docs/11_DEPLOYMENT_AND_OPERATIONS.md). The startup script expects the local volumes and containers to exist already.

## Develop and verify

Prerequisites are the .NET SDK pinned in [global.json](global.json), Node and npm pinned in [frontend/package.json](frontend/package.json), and MySQL 8.4 for database integration tests.

```powershell
dotnet restore backend/Conex360.sln --locked-mode
dotnet test backend/Conex360.sln -c Release --no-restore
cd frontend
npm ci
npm run lint
npm run typecheck
npm test
npm run build
```

The [GitHub Actions workflow](.github/workflows/foundation.yml) also checks formatting, dependencies, and browser smoke tests. Real MySQL tests explicitly opt into an isolated test database.

## Host the application

Use the [deployment and recovery guide](docs/11_DEPLOYMENT_AND_OPERATIONS.md) for staging and production requirements. The Windows review stack and its Workbench override are configured for local development. Production needs its own HTTPS ingress, private database, persisted application storage, secrets, and tested backups.

See [project status and decisions](docs/12_DECISION_LOG.md) for progress, current boundaries, and remaining launch work.
