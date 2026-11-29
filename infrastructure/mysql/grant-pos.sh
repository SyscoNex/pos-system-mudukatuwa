#!/usr/bin/env bash
set -euo pipefail
MYSQL_PWD="$(cat /run/secrets/mysql_root_password)" mysql --protocol=socket --user=root <<'SQL'
GRANT SELECT, INSERT ON conex360_auth_review.sales_invoices TO 'conex_runtime'@'%';
GRANT SELECT, INSERT ON conex360_auth_review.customer_returns TO 'conex_runtime'@'%';
GRANT SELECT, INSERT ON conex360_auth_review.customer_return_lines TO 'conex_runtime'@'%';
GRANT SELECT, INSERT ON conex360_auth_review.payments TO 'conex_runtime'@'%';
SQL
