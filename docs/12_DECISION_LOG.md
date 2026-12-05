# Project status and decisions

| Area | Status |
| --- | --- |
| P1-01 through P1-07 | Foundation, authentication and tenancy, business setup, outlet access, catalogue, receiving, stock operations, and basic manufacturing implemented. |
| P1-08 | POS, manual payments, returns and refunds, and paired customer display accepted. Thermal printer and physical second monitor remain client acceptance items. |
| Cashier role | Enabled in the local review database by approved migration 0015. The browser flow verified onboarding, scoped outlet access, checkout, display pairing, and role reassignment. |
| P1-09 | Dashboard and reports implemented with browser and focused MySQL verification on synthetic data. Owner review remains pending. No new schema or grants required. |
| P1-10 | Production deployment, recovery rehearsal, and client acceptance remain gated. |

- Phase 1 is online only and uses one default company per tenant. Administrator manages users and sensitive corrections. Staff works at assigned outlets. Cashier can complete checkout and open the paired display at assigned outlets.
- Inventory uses exact base quantities, eligible FEFO selection, per-bucket moving-average cost, immutable posted facts, and explicit transfers through transit. Manufacturing uses actual inputs and one output SKU per completed run.
- Catalogue pricing locks company currency. Base unit identity is immutable and a wrong base unit requires a replacement SKU. Unit conversion factors are explicit.
- Sales support manual cash, card and bank records. Administrators handle discounts, overrides, and returns or refunds. Outstanding sales require an identified customer.
- Reports use committed facts. Returns belong to the return business date and payment periods use business-local dates. Operational margins use carried stock cost. Reports enforce outlet scope and exclude Cashiers.
- Migrations 0000–0015 were executed only on approved isolated targets. The local development project is `conex360`. Its schema remains `conex360_auth_review`. The production migration target and credentials require separate approval.
- Before launch, resolve production domain and proxy settings, operator support and password recovery policy, client printer and display acceptance, and agreed backup retention, recovery point and recovery time. See the [deployment guide](11_DEPLOYMENT_AND_OPERATIONS.md).
