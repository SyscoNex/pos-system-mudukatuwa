# Proposed Phase 1 API contracts

P1-07 manufacturing routes sit under /api/v1/inventory/manufacturing. They use existing context and CSRF checks, exact string decimals and IDs, and a durable operation UUID. Staff DTOs omit cost fields. [Endpoints and permissions](29_MANUFACTURING_IMPLEMENTATION.md)

P1-06 endpoints are under /api/v1/inventory/operations. Posting retains the UUID and decimal string conventions and application authorization. Count entry edits use the snapshot version. [Routes and permission matrix](27_STOCK_OPERATIONS_IMPLEMENTATION.md)

P1-05 adds guarded /api/v1/inventory routes. Opening and receipt commands carry string IDs and decimals, expected catalogue/warehouse versions and a durable UUID. History uses cursor pagination and current outlet scope. See [the API handoff](25_INVENTORY_INCOMING_IMPLEMENTATION.md).

## Implemented P1-04 catalogue
Base /api/v1/catalog: GET/POST/PUT units, categories, suppliers and products (PUT uses /{id}); POST units/defaults; GET products/{id}; GET barcode?value=exact; POST products/{id}/convert. All require current Business context; all master-data writes require Administrator and CSRF. List/detail/exact conversion reads are available to Staff, active records only; convert is a protected POST with CSRF but no business mutation. Admin product detail includes purchasePrice; Staff detail and barcode DTOs omit that field entirely. Prices/factors/quantities and unsigned IDs remain JSON strings; null price differs from zero. Product writes contain the complete retained, versioned unit/barcode aggregate. Ownership and base-unit identities cannot be reassigned. Full endpoint/response details and usage: docs/23. Later proposals below are not implemented until their milestone.

P1-03 actual /api/v1/organization routes and access matrix: docs/21_OUTLETS_WAREHOUSES_USERS_IMPLEMENTATION.md. Outlets/warehouses/users GET/POST and versioned PUT, authorized warehouse locations, GET/POST working context. Existing cookie/CSRF/origin/active-membership/company/context-revision checks apply. One-time Staff credentials never enter logs/browser persistence; no public existing-identity linkage.


## Implemented P1-02 / future display contracts
Actual authentication/business endpoints, CSRF headers, string IDs, context/row versions and errors: [implementation report](19_AUTH_BUSINESS_IMPLEMENTATION.md). Later endpoint proposals below remain unimplemented. No public registration or client-tenant-ID authorization.
P1-08 distinguishes provisional cart from server-confirmed totals and committed payment. Customer display receives a separate sanitized allowlisted DTO over BroadcastChannel, never backend entities or privileged commands. See [display protocol](20_CUSTOMER_DISPLAY.md).

The foundation health endpoints remain; readiness checks the database when configured, while liveness stays process-only. Browser requests use same-origin /api/v1. Tenant/default company resolve from the authenticated active membership; there is no client tenant/company authority. Multi-membership selection validates a granted membership server-side. Authentication, organization and catalogue routes described above are implemented; later operational contracts below remain proposals.

Implemented foundation conventions: private/no-store API responses, safe problem details with code/traceId, structured redacted request/error logs, .NET validation registration and strict decimal/ulong string converters. There is no request-body business endpoint yet; module-specific bounds and authorization belong in their future slices.

| Endpoint group | Proposed behavior |
|---|---|
| POST /auth/login, /auth/logout, /auth/change-password; GET /auth/session | .NET owns cookie/session, revocation and CSRF behavior |
| GET/PATCH /business | Profile/logo reference/currency/timezone; prohibit unsafe currency changes after use |
| GET/POST/PATCH /users; POST /users/{id}/reset-password | Own-tenant Administrator; protect last active Admin, global-user reset boundaries |
| GET/POST/PATCH /outlets, /warehouses | Authorized lists and Admin setup; internal transit excluded |
| GET/POST/PATCH /items, /categories, /units, /suppliers, /customers | Scoped catalog/contacts; no generic cross-module CRUD |
| POST /opening-stock, /goods-receipts | Explicit quantities/lots/costs; once-only Inventory posting |
| GET /inventory/balances, /inventory/movements, /inventory/expiry | Bounded authorized warehouse/lot data and separate availability/transit |
| POST /transfers; POST /transfers/{id}/confirm | Draft then source-authorized reservation; destination requester cannot reserve arbitrary source stock |
| POST /transfers/{id}/dispatches | Exact source bucket allocations, approved request remainder |
| POST /transfers/{id}/dispatches/{dispatchId}/receipts | Partial/full exact dispatch-allocation receipt |
| POST /transfers/{id}/dispatches/{dispatchId}/resolutions | Admin loss/return with reason and original allocation |
| POST /transfers/{id}/cancel-remainder | Undisbursed remainder only; linked cancellation/reservation release |
| POST /stock-adjustments, /stock-waste | Admin, reason and cost/reservation rules |
| POST /stock-counts; POST /stock-counts/{id}/complete or /cancel | Logical freeze/snapshot, Admin variance posting or audited release |
| POST /manufacturing/runs | Completed actual input/output transaction; no WIP/order planning |
| POST /pos/quote, /pos/sales | Server price/discount math and once-only online sale/manual payments |
| GET /sales/{id}/receipt | Posted immutable snapshots; reprints audited |
| POST /pos/sales/{id}/payments, /pos/sales/{id}/returns | Original-source locks and cumulative amount/quantity caps |
| POST /sales/{id}/refunds | Manual confirmed refund linked to return and capped by recorded receipts |
| GET /reports/{allowlistedKey}, /audit | Authorized bounded operational views; CSV escaping where enabled |

New routes require idempotency on business mutations; edits require expectedVersion/If-Match. Not every master-data operation needs a durable document, but all mutations need audit. POST /sales/quote has no side effects.

Use JSON string IDs and decimal strings, ISO local dates and UTC ISO timestamps. Define one canonical idempotency hash version with normalized validated DTO values; repeated identical key/hash returns original business identity/result, changed payload conflicts. Scope by tenant/company/membership/command and persist result in the transaction.
Use 401 unauthenticated; 403 or consistently non-disclosing 404 for inaccessible resources; 409 state/version/idempotency/stock conflict; 400 malformed input; 422 rejected valid policy input. Stable problem code, traceId and safe field errors; never raw SQL.
Bound page size and date range with allowlisted filters/sorts; stable date/id cursor. No unbounded company exports or user-supplied SQL/report names.

Illustrative receipt allocation: dispatchAllocationId string, destinationLocationId string, quantityBase decimal string and AVAILABLE/HOLD/DAMAGED disposition. Backend derives item/lot/company/remaining value; it rejects substituted references and unavailable quantity. Warehouse/type/stage/source relationships are independently checked.
Exact payload fields, path names, cookie/CSRF details and OpenAPI generation need approval with each slice. No tax, GL, period, offline operation, subscription or provider webhook routes in Phase 1.
