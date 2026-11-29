ALTER TABLE document_lines
 ADD sale_line_group SMALLINT UNSIGNED NULL,
 ADD selling_unit_price DECIMAL(24,6) NULL,
 ADD sale_gross DECIMAL(24,6) NULL,
 ADD sale_net DECIMAL(24,6) NULL,
 ADD sale_override_reason VARCHAR(200) NULL,
 ADD KEY ix_sale_line_group(tenant_id,company_id,document_id,sale_line_group),
 ADD CONSTRAINT ck_sale_commercial_line CHECK (
   (sale_line_group IS NULL AND selling_unit_price IS NULL AND sale_gross IS NULL AND sale_net IS NULL AND sale_override_reason IS NULL)
   OR (sale_line_group IS NOT NULL AND sale_line_group>0 AND production_role IS NULL AND stock_condition='AVAILABLE'
       AND selling_unit_price IS NOT NULL AND selling_unit_price>=0 AND sale_gross IS NOT NULL
       AND sale_net IS NOT NULL AND sale_net>=0 AND sale_gross>=sale_net)
 );
-- statement-break
ALTER TABLE stock_entries ADD UNIQUE KEY uq_pos_entry_link
 (tenant_id,company_id,document_id,line_id,id,warehouse_id,item_id,lot_id);
-- statement-break
CREATE TABLE sales_invoices (
 tenant_id BIGINT UNSIGNED NOT NULL,
 company_id BIGINT UNSIGNED NOT NULL,
 document_id BIGINT UNSIGNED NOT NULL,
 document_type VARCHAR(20) CHARACTER SET ascii COLLATE ascii_bin NOT NULL DEFAULT 'SALE',
 warehouse_id BIGINT UNSIGNED NOT NULL,
 customer_id BIGINT UNSIGNED NULL,
 customer_name VARCHAR(200) NULL,
 business_name VARCHAR(200) NOT NULL,
 business_phone VARCHAR(50) NULL,
 business_address VARCHAR(600) NULL,
 outlet_name VARCHAR(200) NOT NULL,
 outlet_address VARCHAR(600) NULL,
 gross_total DECIMAL(24,6) NOT NULL,
 discount_reason VARCHAR(200) NULL,
 PRIMARY KEY(tenant_id,company_id,document_id),
 UNIQUE KEY uq_sales_warehouse(tenant_id,company_id,document_id,warehouse_id),
 KEY ix_sales_history(tenant_id,company_id,warehouse_id,document_id),
 KEY ix_sales_customer(tenant_id,company_id,customer_id,document_id),
 FOREIGN KEY(tenant_id,company_id,document_id,document_type) REFERENCES documents(tenant_id,company_id,id,document_type),
 FOREIGN KEY(tenant_id,company_id,document_id,warehouse_id) REFERENCES documents(tenant_id,company_id,id,warehouse_id),
 FOREIGN KEY(tenant_id,company_id,customer_id) REFERENCES parties(tenant_id,company_id,id),
 CHECK(document_type='SALE' AND gross_total>=0 AND ((customer_id IS NULL)=(customer_name IS NULL)))
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
-- statement-break
CREATE TABLE customer_returns (
 tenant_id BIGINT UNSIGNED NOT NULL,
 company_id BIGINT UNSIGNED NOT NULL,
 document_id BIGINT UNSIGNED NOT NULL,
 document_type VARCHAR(20) CHARACTER SET ascii COLLATE ascii_bin NOT NULL DEFAULT 'SALE_RETURN',
 warehouse_id BIGINT UNSIGNED NOT NULL,
 sale_id BIGINT UNSIGNED NOT NULL,
 reason VARCHAR(200) NOT NULL,
 PRIMARY KEY(tenant_id,company_id,document_id),
 UNIQUE KEY uq_return_sale(tenant_id,company_id,document_id,sale_id),
 UNIQUE KEY uq_return_sale_warehouse(tenant_id,company_id,document_id,sale_id,warehouse_id),
 KEY ix_returns_sale(tenant_id,company_id,sale_id,document_id),
 FOREIGN KEY(tenant_id,company_id,document_id,document_type) REFERENCES documents(tenant_id,company_id,id,document_type),
 FOREIGN KEY(tenant_id,company_id,document_id,warehouse_id) REFERENCES documents(tenant_id,company_id,id,warehouse_id),
 FOREIGN KEY(tenant_id,company_id,sale_id,warehouse_id) REFERENCES sales_invoices(tenant_id,company_id,document_id,warehouse_id),
 CHECK(document_type='SALE_RETURN' AND CHAR_LENGTH(TRIM(reason))>0)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
-- statement-break
CREATE TABLE customer_return_lines (
 tenant_id BIGINT UNSIGNED NOT NULL,
 company_id BIGINT UNSIGNED NOT NULL,
 return_id BIGINT UNSIGNED NOT NULL,
 return_line_id BIGINT UNSIGNED NOT NULL,
 return_entry_id BIGINT UNSIGNED NOT NULL,
 sale_id BIGINT UNSIGNED NOT NULL,
 sale_line_id BIGINT UNSIGNED NOT NULL,
 issue_entry_id BIGINT UNSIGNED NOT NULL,
 warehouse_id BIGINT UNSIGNED NOT NULL,
 item_id BIGINT UNSIGNED NOT NULL,
 lot_id BIGINT UNSIGNED NOT NULL,
 credit_amount DECIMAL(24,6) NOT NULL,
 PRIMARY KEY(tenant_id,company_id,return_id,return_line_id),
 UNIQUE KEY uq_return_entry(tenant_id,company_id,return_entry_id),
 KEY ix_returns_issue(tenant_id,company_id,issue_entry_id,return_id),
 FOREIGN KEY(tenant_id,company_id,return_id,sale_id,warehouse_id)
  REFERENCES customer_returns(tenant_id,company_id,document_id,sale_id,warehouse_id),
 FOREIGN KEY(tenant_id,company_id,sale_id,sale_line_id,issue_entry_id,warehouse_id,item_id,lot_id)
  REFERENCES stock_entries(tenant_id,company_id,document_id,line_id,id,warehouse_id,item_id,lot_id),
 FOREIGN KEY(tenant_id,company_id,return_id,return_line_id,return_entry_id,warehouse_id,item_id,lot_id)
  REFERENCES stock_entries(tenant_id,company_id,document_id,line_id,id,warehouse_id,item_id,lot_id),
 CHECK(credit_amount>=0)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
-- statement-break
CREATE TABLE payments (
 tenant_id BIGINT UNSIGNED NOT NULL,
 company_id BIGINT UNSIGNED NOT NULL,
 id BIGINT UNSIGNED NOT NULL AUTO_INCREMENT PRIMARY KEY,
 sale_id BIGINT UNSIGNED NOT NULL,
 return_id BIGINT UNSIGNED NULL,
 actor_membership_id BIGINT UNSIGNED NOT NULL,
 method VARCHAR(12) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
 direction VARCHAR(6) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
 amount DECIMAL(24,6) NOT NULL,
 cash_tender DECIMAL(24,6) NULL,
 cash_change DECIMAL(24,6) NULL,
 reason VARCHAR(200) NULL,
 posted_at DATETIME(6) NOT NULL,
 operation_key BINARY(16) NULL,
 request_hash BINARY(32) NULL,
 KEY ix_payments_sale(tenant_id,company_id,sale_id,id),
 KEY ix_payments_return(tenant_id,company_id,return_id,sale_id),
 UNIQUE KEY uq_payment_operation(tenant_id,company_id,actor_membership_id,operation_key),
 FOREIGN KEY(tenant_id,company_id,sale_id) REFERENCES sales_invoices(tenant_id,company_id,document_id),
 FOREIGN KEY(tenant_id,company_id,return_id,sale_id) REFERENCES customer_returns(tenant_id,company_id,document_id,sale_id),
 FOREIGN KEY(tenant_id,actor_membership_id) REFERENCES tenant_memberships(tenant_id,id),
 CHECK(amount>0 AND method IN ('CASH','CARD_MANUAL','BANK_MANUAL') AND direction IN ('IN','REFUND')),
 CHECK((operation_key IS NULL)=(request_hash IS NULL)),
 CHECK((direction='REFUND' AND return_id IS NOT NULL AND reason IS NOT NULL AND CHAR_LENGTH(TRIM(reason))>0)
       OR (direction='IN' AND return_id IS NULL AND reason IS NULL)),
 CHECK((method='CASH' AND direction='IN' AND cash_tender IS NOT NULL AND cash_change IS NOT NULL
        AND cash_tender>=amount AND cash_change=cash_tender-amount)
       OR ((method<>'CASH' OR direction='REFUND') AND cash_tender IS NULL AND cash_change IS NULL))
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
