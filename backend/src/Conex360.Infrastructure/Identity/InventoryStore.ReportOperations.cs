namespace Conex360.Infrastructure.Identity;

public sealed partial class InventoryStore
{
    private const string TodaySales = """
        SELECT currency_code Currency,SUM(amount) 'Net sales'
        FROM (
          SELECT currency_code,operational_total amount FROM scoped_docs WHERE business_date=@today AND document_type='SALE'
          UNION ALL
          SELECT currency_code,-operational_total FROM scoped_docs WHERE business_date=@today AND document_type='SALE_RETURN'
        ) today_sales GROUP BY currency_code ORDER BY currency_code
        """;

    private const string SaleDocuments = """
        SELECT d.document_number Document,COALESCE(cr.sale_id,d.id) 'Sale ID',d.business_date 'Business date',
          d.outlet Outlet,d.document_type Type,d.currency_code Currency,d.operational_total Amount
        FROM period_docs d
        LEFT JOIN customer_returns cr ON cr.tenant_id=@tenant AND cr.company_id=@company AND cr.document_id=d.id
        JOIN sales_invoices si ON si.tenant_id=@tenant AND si.company_id=@company AND si.document_id=COALESCE(cr.sale_id,d.id)
        WHERE d.document_type IN ('SALE','SALE_RETURN') AND (@party IS NULL OR si.customer_id=@party)
          AND (@search IS NULL OR LOCATE(@search,d.document_number)>0)
        ORDER BY d.business_date DESC,d.id DESC
        """;

    private const string MovementReport = """
        SELECT d.document_number Document,d.document_type Action,d.business_date 'Business date',d.posted_at 'Posted (UTC)',
          d.outlet Outlet,d.warehouse_name Warehouse,l.sku SKU,l.item_name Product,l.item_id AS product_image_item,l.lot_code Lot,u.code 'Base unit',
          e.stock_condition 'Condition',e.quantity_base Quantity
        FROM period_docs d JOIN stock_entries e ON e.tenant_id=@tenant AND e.company_id=@company AND e.document_id=d.id
        JOIN authorized a ON a.id=e.warehouse_id
        JOIN document_lines l ON l.tenant_id=@tenant AND l.company_id=@company AND l.id=e.line_id
        JOIN items i ON i.tenant_id=@tenant AND i.company_id=@company AND i.id=e.item_id
        JOIN units u ON u.tenant_id=@tenant AND u.company_id=@company AND u.id=i.base_unit_id
        WHERE
        """ + " " + ItemFilter + " ORDER BY d.business_date DESC,e.id DESC";

    private static string CountReport(bool admin) => """
        SELECT d.document_number Document,d.business_date 'Business date',d.outlet Outlet,d.warehouse_name Warehouse,c.status Status,
          i.sku SKU,l.lot_code Lot,u.code 'Base unit',cl.stock_condition 'Condition',cl.expected_quantity Expected,cl.actual_quantity Actual,
          cl.actual_quantity-cl.expected_quantity Variance
        """ + (admin ? ",cl.expected_value 'Expected carried value' " : " ") + """
        FROM period_docs d JOIN stock_counts c ON c.tenant_id=@tenant AND c.company_id=@company AND c.count_id=d.id
        LEFT JOIN stock_count_lines cl ON cl.tenant_id=@tenant AND cl.company_id=@company AND cl.count_id=c.count_id
        LEFT JOIN lots l ON l.tenant_id=@tenant AND l.company_id=@company AND l.id=cl.lot_id
        LEFT JOIN items i ON i.tenant_id=@tenant AND i.company_id=@company AND i.id=cl.item_id
        LEFT JOIN units u ON u.tenant_id=@tenant AND u.company_id=@company AND u.id=i.base_unit_id
        WHERE
        """ + " " + ItemFilter + " ORDER BY d.business_date DESC,d.id DESC,cl.bucket_id";

    private const string ReceiptSource = """
        FROM period_docs d JOIN goods_receipts gr ON gr.tenant_id=@tenant AND gr.company_id=@company AND gr.document_id=d.id
        JOIN document_lines l ON l.tenant_id=@tenant AND l.company_id=@company AND l.document_id=d.id
        JOIN items i ON i.tenant_id=@tenant AND i.company_id=@company AND i.id=l.item_id
        JOIN units u ON u.tenant_id=@tenant AND u.company_id=@company AND u.id=i.base_unit_id
        WHERE (@party IS NULL OR gr.supplier_id=@party) AND
        """;

    private static string ReceiptReport(bool admin) => """
        SELECT d.document_number Document,d.id 'Receipt ID',d.business_date 'Business date',d.outlet Outlet,d.warehouse_name Warehouse,
          gr.supplier_name Supplier,l.sku SKU,l.item_name Product,l.item_id AS product_image_item,l.unit_code Unit,l.entered_quantity Quantity,l.lot_code Lot,
          l.expires_on Expiry,l.stock_condition Disposition
        """ + (admin ? ",d.currency_code Currency,l.entered_unit_cost 'Recorded unit cost',l.carried_value 'Carried value' " : " ")
        + ReceiptSource + " " + ItemFilter + " ORDER BY d.business_date DESC,d.id DESC,l.line_number";

    private static string ReceiptTotals(bool admin) => """
        SELECT gr.supplier_name Supplier,l.sku SKU,MAX(l.item_name) Product,l.item_id AS product_image_item,u.code 'Base unit',l.stock_condition Disposition,
          SUM(l.base_quantity) 'Received quantity'
        """ + (admin ? ",d.currency_code Currency,SUM(l.carried_value) 'Receiving value' " : " ")
        + ReceiptSource + " " + ItemFilter + """
           GROUP BY gr.supplier_id,gr.supplier_name,l.item_id,l.sku,u.code,l.stock_condition
        """ + (admin ? ",d.currency_code" : "") + """
           ORDER BY gr.supplier_id,gr.supplier_name,l.item_id,l.sku,u.code,l.stock_condition
        """ + (admin ? ",d.currency_code" : "");

    private static string ManufacturingReport(bool admin, bool recent) => """
        SELECT d.document_number Document,d.business_date 'Business date',d.outlet Outlet,d.warehouse_name Warehouse,
          l.production_role Role,l.sku SKU,l.item_name Product,l.item_id AS product_image_item,l.lot_code Lot,u.code 'Base unit',l.base_quantity Quantity
        """ + (admin ? ",d.currency_code Currency,l.carried_value 'Carried value' " : " ") + """
        FROM scoped_docs d JOIN production_events p ON p.tenant_id=@tenant AND p.company_id=@company AND p.document_id=d.id
        JOIN document_lines l ON l.tenant_id=@tenant AND l.company_id=@company AND l.document_id=d.id
        JOIN items i ON i.tenant_id=@tenant AND i.company_id=@company AND i.id=l.item_id
        JOIN units u ON u.tenant_id=@tenant AND u.company_id=@company AND u.id=i.base_unit_id
        WHERE
        """ + (recent ? " l.production_role='OUTPUT' AND " : " d.business_date BETWEEN @from AND @to AND ")
        + ItemFilter + " ORDER BY d.business_date DESC,d.id DESC,l.line_number";

    private static string TransferReport(bool pending) => """
        , eligible_requests AS (
          SELECT t.request_id,t.cancellation_id,d.business_date,d.document_number,src.name source_name,dst.name destination_name
          FROM stock_transfers t JOIN documents d ON d.tenant_id=@tenant AND d.company_id=@company AND d.id=t.request_id
          JOIN warehouses src ON src.tenant_id=@tenant AND src.company_id=@company AND src.id=t.source_warehouse_id
          JOIN warehouses dst ON dst.tenant_id=@tenant AND dst.company_id=@company AND dst.id=t.destination_warehouse_id
          WHERE t.tenant_id=@tenant AND t.company_id=@company AND EXISTS (
            SELECT 1 FROM authorized a WHERE a.id IN (t.source_warehouse_id,t.destination_warehouse_id))
        """ + (pending ? " " : " AND d.business_date BETWEEN @from AND @to ") + """
        ), receipts AS (
          SELECT r.dispatch_allocation_id,SUM(r.quantity) received,SUM(IF(e.stock_condition='DAMAGED',r.quantity,0)) damaged
          FROM transfer_receipt_allocations r JOIN stock_entries e ON e.tenant_id=@tenant AND e.company_id=@company AND e.id=r.destination_entry_id
          WHERE r.tenant_id=@tenant AND r.company_id=@company GROUP BY r.dispatch_allocation_id
        ), resolutions AS (
          SELECT dispatch_allocation_id,SUM(IF(disposition='LOSS',quantity,0)) lost,SUM(IF(disposition='RETURN',quantity,0)) returned
          FROM transfer_resolution_allocations WHERE tenant_id=@tenant AND company_id=@company GROUP BY dispatch_allocation_id
        ), dispatches AS (
          SELECT a.reservation_id,SUM(a.quantity) dispatched,SUM(COALESCE(r.received,0)) received,SUM(COALESCE(r.damaged,0)) damaged,
            SUM(COALESCE(x.lost,0)) lost,SUM(COALESCE(x.returned,0)) returned
          FROM transfer_dispatch_allocations a LEFT JOIN receipts r ON r.dispatch_allocation_id=a.id
          LEFT JOIN resolutions x ON x.dispatch_allocation_id=a.id
          WHERE a.tenant_id=@tenant AND a.company_id=@company GROUP BY a.reservation_id
        ), progress AS (
          SELECT s.request_line_id,SUM(s.reserved_quantity-s.consumed_quantity-s.released_quantity) reserved,
            SUM(COALESCE(d.dispatched,0)) dispatched,SUM(COALESCE(d.received,0)) received,SUM(COALESCE(d.damaged,0)) damaged,
            SUM(COALESCE(d.lost,0)) lost,SUM(COALESCE(d.returned,0)) returned
          FROM eligible_requests t JOIN stock_reservations s ON s.tenant_id=@tenant AND s.company_id=@company AND s.request_id=t.request_id
          LEFT JOIN dispatches d ON d.reservation_id=s.id GROUP BY s.request_line_id
        )
        SELECT t.document_number Document,t.business_date 'Request date',t.source_name Source,t.destination_name Destination,
          l.sku SKU,l.item_name Product,l.item_id AS product_image_item,u.code 'Base unit',l.base_quantity Requested,COALESCE(p.reserved,0) Reserved,
          COALESCE(p.dispatched,0) Dispatched,COALESCE(p.received,0) Received,COALESCE(p.damaged,0) 'Damaged receipts',
          COALESCE(p.lost,0) Lost,COALESCE(p.returned,0) 'Returned to source',
          IF(t.cancellation_id IS NULL,0,l.base_quantity-COALESCE(p.dispatched,0)) Cancelled,
          COALESCE(p.dispatched-p.received-p.lost-p.returned,0) 'In transit'
        FROM eligible_requests t JOIN document_lines l ON l.tenant_id=@tenant AND l.company_id=@company AND l.document_id=t.request_id
        JOIN items i ON i.tenant_id=@tenant AND i.company_id=@company AND i.id=l.item_id
        JOIN units u ON u.tenant_id=@tenant AND u.company_id=@company AND u.id=i.base_unit_id
        LEFT JOIN progress p ON p.request_line_id=l.id
        WHERE
        """ + " " + ItemFilter + (pending ? """
           AND ((t.cancellation_id IS NULL AND l.base_quantity>COALESCE(p.dispatched,0))
                OR COALESCE(p.dispatched-p.received-p.lost-p.returned,0)>0)
        """ : "") + " ORDER BY t.business_date DESC,t.request_id DESC,l.line_number";

    private const string AuditReport = """
        SELECT occurred_at 'Occurred (UTC)',COALESCE(CAST(actor_membership_id AS CHAR),operator_reference) Actor,
          action Action,entity_type Entity,entity_id Reference,reason Reason,correlation_id Correlation
        FROM audit_events WHERE tenant_id=@tenant AND company_id=@company
          AND occurred_at>=@utcStart AND occurred_at<@utcEnd
          AND (@actorFilter IS NULL OR actor_membership_id=@actorFilter)
          AND (@action IS NULL OR action=@action) AND (@entity IS NULL OR entity_type=@entity)
        ORDER BY occurred_at DESC,id DESC
        """;
}
