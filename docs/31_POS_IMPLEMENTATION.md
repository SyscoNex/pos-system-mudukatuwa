# P1-08 POS, customers, payments, returns and customer display

P1-08 is complete and ready for owner review. SysConex approved the SQL and policies on 29 November 2026. Review-stack POS was enabled after isolated database and browser verification. API database readiness is healthy. [Database and policy review](32_P1_08_DATABASE_REVIEW.md)

## Delivered in code

- The cashier searches by name/SKU or scans exact barcodes, chooses a selling unit and ordinary warehouse, and reviews a server-calculated quote before confirming. Discounts and overrides require Administrator permission and a reason.
- Posting revalidates the quote, warehouse, current grant, eligible FEFO allocations, reservations and count freezes inside the existing inventory transaction. Sales append stock and payment facts and use a durable UUID for retry and result lookup. The tab retains unresolved checkout input for retries across refresh where session storage is available. The snapshot is scoped to the authenticated context and is cleared on sign-out or invalidation.
- Customers use scoped parties with optional shared supplier identity. Manual cash, card and bank records support splits, outstanding balances, and later payments. Unpaid and partial sales require an identified active customer. Original receipts use immutable snapshots and original payment records. Reprints are audited. Later payments and returns appear separately in Sales history.
- Administrators can return original stock allocations into HOLD, DAMAGED or explicitly approved eligible AVAILABLE storage and record manually confirmed refunds. Partial returns preserve remaining original quantity, net commercial credit and carried value. Reconciliation checks commercial totals, stock entries, allocations, refund caps and existing ledger projections.
- The display uses an origin- and window-checked opener handshake to share an in-memory 256-bit BroadcastChannel capability. It publishes allowlisted complete snapshots and separates cart, quote, processing, failure/uncertainty and committed sale. Heartbeat is 2 seconds, stale after 6 seconds, and clear after 15 seconds. Completion clears after 5 seconds. The cashier checks session validity without extending idle time. Tab storage carries unresolved checkout input only. It excludes credentials and the display capability. Display requests only resynchronize their paired window.

Migrations 0013–0014 add sales_invoices, customer_returns, customer_return_lines and payments. Posted facts are immutable. The existing stock ledger, locks, idempotency and database identities are reused. No dependency versions changed.

## Endpoints and access

| API under /api/v1/pos | Scope |
|---|---|
| POST /quote, /sales | Administrator or Staff in an authorized selling warehouse. Discounts and overrides are Administrator only |
| GET /sales, /sales/{id}, /checkout-results/{operationId} | Authorized outlet. Operation lookup additionally requires the original actor |
| POST /sales/{id}/reprint | Authorized outlet and audited original receipt |
| POST /sales/{id}/payments | Authorized incoming payment. Refunds require Administrator and original return |
| POST /sales/{id}/returns | Administrator in the authorized original warehouse |
| GET and POST /customers, PUT /customers/{id} | Administrator manages customers. Staff with outlet access reads active records and creates or edits active customer-only contacts |
| GET /reconcile | Administrator |

## Review verification

Local checks used the locked dependencies and workspace Node. Commands included `dotnet format --verify-no-changes`, `dotnet build -c Release`, `dotnet test -c Release`, `npm run lint`, `npm run typecheck`, `npm test`, `npm run build` and `docker compose config --quiet` for both targets.

| Check | Result |
|---|---|
| Backend Release build and host tests | Passed, zero warnings or errors. 34 unit and 10 HTTP tests passed. 14 opt-in MySQL tests skipped |
| Frontend lint, type check, unit tests and production build | Passed locally. 12 unit tests passed, including display allowlist, ordering, resynchronization and freshness |
| Review and private clean Compose config | Passed configuration validation. Earlier migration files retain their contents |
| MySQL upgrade, clean install, runtime grants, concurrency and rollback | Passed after owner approval on 29 November 2026. Clean installation applied 0000–0014 and passed checksum replay. Review upgrade applied 0013–0014 and preserved all 63 tenants and 80 documents present before synthetic testing. The focused integrity scenario passed on both targets. Runtime grants on the four POS tables are SELECT and INSERT. |
| Two-window Playwright checkout, return UI, responsive smoke and screenshots | Passed against the private synthetic stack. Verified rejected tender, authoritative totals, payment and change, refresh and resynchronization, cashier isolation, reset, reprinting without a duplicate sale, original-sale return, manual refund and a mobile-width smoke check. The first run exposed an empty-cart welcome-state issue, which was corrected. [Cashier](../artifacts/p108-clean/p108-cashier.png) · [Customer-facing display](../artifacts/p108-clean/p108-display.png) |
| Extended monitor and 80mm thermal printer | Client UAT pending |

After approval and successful isolated integrity verification, enable Inventory:PosEnabled on the review API with CONEX360_REVIEW_POS_ENABLED=true. Preserve the Auth Review and Workbench overrides and the existing stock operation and manufacturing flags. Open /pos and choose the authorized outlet and selling warehouse. Scan or search for an in-stock item, review the server quote and confirm the manually recorded payments. Print from the confirmed result. Use /pos/sales for history, reprint, settlement and returns. Select Open Customer Display, move the popup to the extended monitor, and use Toggle fullscreen. Both windows need the same browser profile and origin. A device on the network requires future secure pairing.

Next milestone after P1-08 verification and owner review is P1-09 Dashboard and Operational Reports.
