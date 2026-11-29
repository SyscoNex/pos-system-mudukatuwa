using Conex360.Application.Inventory;
using Conex360.Domain.Identity;

namespace Conex360.Infrastructure.Identity;

public sealed partial class InventoryStore
{
    private static Task<IReadOnlyList<StockOperationDifference>> PosDifferences(Scope s) =>
        s.List("""
            WITH sale_lines AS (
              SELECT l.document_id,l.id,l.sale_line_group,l.base_quantity,l.entered_quantity*l.conversion_factor AS expected,
                l.sale_net,l.sale_gross,COUNT(e.id) entry_count,SUM(e.quantity_base) quantity,SUM(e.value_delta) value_delta,l.carried_value
              FROM document_lines l JOIN sales_invoices si ON si.tenant_id=l.tenant_id AND si.company_id=l.company_id AND si.document_id=l.document_id
              LEFT JOIN stock_entries e ON e.tenant_id=l.tenant_id AND e.company_id=l.company_id AND e.document_id=l.document_id AND e.line_id=l.id
              WHERE l.tenant_id=@tenant AND l.company_id=@company
              GROUP BY l.document_id,l.id,l.sale_line_group,l.base_quantity,expected,l.sale_net,l.sale_gross,l.carried_value
            ), sale_totals AS (
              SELECT document_id,SUM(sale_net) net,SUM(sale_gross) gross,
                SUM(sale_line_group IS NULL OR entry_count<>1 OR NOT(quantity <=> -base_quantity)
                  OR NOT(value_delta <=> -carried_value)) AS errors
              FROM sale_lines GROUP BY document_id
            ), return_totals AS (
              SELECT cr.sale_id,SUM(d.operational_total) credit
              FROM customer_returns cr JOIN documents d ON d.tenant_id=cr.tenant_id AND d.company_id=cr.company_id AND d.id=cr.document_id
              WHERE cr.tenant_id=@tenant AND cr.company_id=@company GROUP BY cr.sale_id
            ), payment_totals AS (
              SELECT sale_id,SUM(CASE WHEN direction='IN' THEN amount ELSE -amount END) paid,
                SUM(CASE WHEN direction='IN' AND operation_key IS NULL THEN amount ELSE 0 END) initial_paid
              FROM payments WHERE tenant_id=@tenant AND company_id=@company GROUP BY sale_id
            ), allocated_returns AS (
              SELECT cr.issue_entry_id,SUM(cr.credit_amount) credit,SUM(re.quantity_base) quantity,SUM(re.value_delta) carried
              FROM customer_return_lines cr JOIN stock_entries re ON re.tenant_id=cr.tenant_id AND re.company_id=cr.company_id AND re.id=cr.return_entry_id
              WHERE cr.tenant_id=@tenant AND cr.company_id=@company GROUP BY cr.issue_entry_id
            )
            SELECT 'SALE',d.id FROM documents d
            JOIN warehouses w ON w.tenant_id=d.tenant_id AND w.company_id=d.company_id AND w.id=d.warehouse_id
            LEFT JOIN sales_invoices si ON si.tenant_id=d.tenant_id AND si.company_id=d.company_id AND si.document_id=d.id
            LEFT JOIN sale_totals t ON t.document_id=d.id LEFT JOIN payment_totals p ON p.sale_id=d.id
            LEFT JOIN return_totals rt ON rt.sale_id=d.id
            WHERE
            """ + WarehouseAccess + """
              AND d.document_type='SALE'
              AND (si.document_id IS NULL OR t.document_id IS NULL OR t.errors<>0 OR t.net<>d.operational_total OR t.gross<>si.gross_total
                OR COALESCE(p.paid,0)<0 OR COALESCE(p.initial_paid,0)>d.operational_total
                OR (si.customer_id IS NULL AND COALESCE(p.initial_paid,0)<>d.operational_total)
                OR COALESCE(rt.credit,0)>d.operational_total
                OR EXISTS (SELECT 1 FROM sale_lines l WHERE l.document_id=d.id GROUP BY l.sale_line_group
                           HAVING SUM(l.base_quantity)<>MIN(l.expected) OR MIN(l.expected)<>MAX(l.expected))
                OR EXISTS (SELECT 1 FROM stock_entries e JOIN allocated_returns a ON a.issue_entry_id=e.id
                           JOIN sale_lines l ON l.document_id=e.document_id AND l.id=e.line_id
                           WHERE e.tenant_id=@tenant AND e.company_id=@company AND e.document_id=d.id
                           AND (a.quantity<=0 OR a.quantity>-e.quantity_base OR a.credit>l.sale_net OR a.carried>-e.value_delta
                             OR (a.quantity=-e.quantity_base AND (a.credit<>l.sale_net OR a.carried<>-e.value_delta)))))
            UNION ALL
            SELECT 'SALE_RETURN',d.id FROM documents d
            JOIN warehouses w ON w.tenant_id=d.tenant_id AND w.company_id=d.company_id AND w.id=d.warehouse_id
            LEFT JOIN customer_returns cr ON cr.tenant_id=d.tenant_id AND cr.company_id=d.company_id AND cr.document_id=d.id
            WHERE
            """ + WarehouseAccess + """
              AND d.document_type='SALE_RETURN'
              AND (cr.document_id IS NULL OR NOT(d.operational_total <=> (
                  SELECT SUM(rl.credit_amount) FROM customer_return_lines rl
                  WHERE rl.tenant_id=@tenant AND rl.company_id=@company AND rl.return_id=d.id))
                OR COALESCE((SELECT SUM(amount) FROM payments p WHERE p.tenant_id=@tenant AND p.company_id=@company AND p.return_id=d.id),0)>d.operational_total
                OR EXISTS (SELECT 1 FROM document_lines l
                   LEFT JOIN customer_return_lines rl ON rl.tenant_id=l.tenant_id AND rl.company_id=l.company_id AND rl.return_id=l.document_id AND rl.return_line_id=l.id
                   LEFT JOIN stock_entries e ON e.tenant_id=rl.tenant_id AND e.company_id=rl.company_id AND e.id=rl.return_entry_id
                   WHERE l.tenant_id=@tenant AND l.company_id=@company AND l.document_id=d.id
                     AND (e.id IS NULL OR e.quantity_base<>l.base_quantity OR e.value_delta<>l.carried_value)))
            LIMIT 100
            """, r => new StockOperationDifference(r.GetString(0), r.GetUInt64(1)));

    public Task<IReadOnlyList<StockOperationDifference>> ReconcilePosAsync(SessionData session, CancellationToken ct) =>
        Pos<IReadOnlyList<StockOperationDifference>>(session, true, async s =>
        [
            .. await PosDifferences(s),
            .. (await BalanceDifferences(s, null, null)).Select(x => new StockOperationDifference("LEDGER", x.BucketId))
        ], ct);
}
