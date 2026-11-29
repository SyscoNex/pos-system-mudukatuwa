CREATE TRIGGER p108_sales_invoices_no_update BEFORE UPDATE ON sales_invoices FOR EACH ROW
 SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT='Posted POS facts are immutable';
-- statement-break
CREATE TRIGGER p108_sales_invoices_no_delete BEFORE DELETE ON sales_invoices FOR EACH ROW
 SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT='Posted POS facts are immutable';
-- statement-break
CREATE TRIGGER p108_customer_returns_no_update BEFORE UPDATE ON customer_returns FOR EACH ROW
 SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT='Posted POS facts are immutable';
-- statement-break
CREATE TRIGGER p108_customer_returns_no_delete BEFORE DELETE ON customer_returns FOR EACH ROW
 SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT='Posted POS facts are immutable';
-- statement-break
CREATE TRIGGER p108_customer_return_lines_no_update BEFORE UPDATE ON customer_return_lines FOR EACH ROW
 SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT='Posted POS facts are immutable';
-- statement-break
CREATE TRIGGER p108_customer_return_lines_no_delete BEFORE DELETE ON customer_return_lines FOR EACH ROW
 SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT='Posted POS facts are immutable';
-- statement-break
CREATE TRIGGER p108_payments_no_update BEFORE UPDATE ON payments FOR EACH ROW
 SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT='Posted POS facts are immutable';
-- statement-break
CREATE TRIGGER p108_payments_no_delete BEFORE DELETE ON payments FOR EACH ROW
 SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT='Posted POS facts are immutable';
