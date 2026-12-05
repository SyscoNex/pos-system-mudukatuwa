# Conex360 repository instructions

Start with [README.md](README.md), [project status and decisions](docs/12_DECISION_LOG.md), and the [deployment guide](docs/11_DEPLOYMENT_AND_OPERATIONS.md). For the local stack use `scripts/Local-Conex360.ps1`. The Compose project is `conex360` and the development schema is `conex360_auth_review`. Both local Compose files are needed to attach the existing volumes. Preserve read-only Workbench on localhost:3307 and exclude SchoolGrid and production from local commands.

## Scope and authorization

- Work in small reviewable slices. P1-09 reporting is in review. P1-10 implementation and production deployment require owner authorization.
- Separately review and approve new database initialization, migration execution, and targets. Startup does not run migrations. Keep migration and runtime identities separate. Preserve `database/reference/01_schema.sql` byte-for-byte as historical reference.
- Get explicit authorization for destructive operations, production changes, remote Git operations, and paid services. Keep secrets out of source, browser bundles, and logs.

## Engineering invariants

- Derive tenant, company, branch, and warehouse scope from the authenticated membership and authorized resource. Client IDs only select resources. Apply scope to queries, joins, writes, files, caches, and reports.
- Within an inventory transaction, append immutable stock entries and update locked balances. Use exact decimal base quantities, prohibit negative physical stock and over-reservation, and route opening stock and corrections through documents.
- Dispatch moves stock into dedicated transit atomically. Receipts use the original allocation and preserve lot, quantity, condition, and carried cost. Account for damage, loss, and returned transit explicitly.
- Select eligible stock by FEFO and use moving-average operational cost per bucket. Commit document, ledger and projections, payment facts, audit, and idempotent result atomically when relevant.
- Use C# decimal and MySQL DECIMAL. Serialize IDs and decimal values as strings. Use UTC timestamps and the business timezone for reporting dates. Retain online-only checkout and the same-browser customer display.
- Keep the API authoritative for security and posting. Use focused, parameterized SQL, expected versions, stable lock ordering, and tests against real MySQL for inventory concurrency, rollback, replay, and constraints. Keep private frontend responses out of shared caches.
- Report actual verification, including skipped tests and the impact on stock, cost, authorization, and migrations.
