using System.Data;
using System.Globalization;
using Conex360.Application.Identity;
using Conex360.Application.Inventory;
using Conex360.Domain.Identity;

namespace Conex360.Infrastructure.Identity;

public sealed partial class InventoryStore
{
    private const int ReportPageSize = 100;
    private const int ReportExportLimit = 10000;

    private const string ReportScope = """
        WITH authorized AS (
          SELECT w.id,w.branch_id,w.name,b.name outlet
          FROM warehouses w JOIN branches b ON b.tenant_id=w.tenant_id AND b.company_id=w.company_id AND b.id=w.branch_id
          WHERE
        """ + WarehouseAccess + """
           AND (@outlet IS NULL OR w.branch_id=@outlet)
           AND (@warehouse IS NULL OR w.id=@warehouse)
        ), scoped_docs AS (
          SELECT d.*,a.outlet,a.branch_id FROM documents d JOIN authorized a ON a.id=d.warehouse_id
          WHERE d.tenant_id=@tenant AND d.company_id=@company
        ), period_docs AS (
          SELECT * FROM scoped_docs WHERE business_date BETWEEN @from AND @to
        )
        """;

    private const string SalesFacts = """
        , commercial AS (
          SELECT d.id,d.business_date,d.branch_id,d.outlet,d.currency_code,si.gross_total gross,
            si.gross_total-d.operational_total discount,d.operational_total sales,0 credit,1 completed
          FROM period_docs d JOIN sales_invoices si ON si.tenant_id=@tenant AND si.company_id=@company AND si.document_id=d.id
          WHERE @party IS NULL OR si.customer_id=@party
          UNION ALL
          SELECT d.id,d.business_date,d.branch_id,d.outlet,d.currency_code,0,0,0,d.operational_total,0
          FROM period_docs d JOIN customer_returns cr ON cr.tenant_id=@tenant AND cr.company_id=@company AND cr.document_id=d.id
          JOIN sales_invoices si ON si.tenant_id=@tenant AND si.company_id=@company AND si.document_id=cr.sale_id
          WHERE @party IS NULL OR si.customer_id=@party
        )
        """;

    private const string SalesAmounts = """
        currency_code AS Currency,SUM(gross) AS Gross,SUM(discount) AS Discounts,SUM(sales) AS Sales,
        SUM(credit) AS Returns,SUM(sales-credit) AS 'Net sales',SUM(completed) AS 'Completed sales'
        """;

    private const string ProductFacts = """
        , product_facts AS (
          SELECT d.currency_code,l.item_id,l.sku,l.item_name,l.sale_net AS net
          FROM period_docs d JOIN document_lines l ON l.tenant_id=@tenant AND l.company_id=@company AND l.document_id=d.id
          JOIN sales_invoices si ON si.tenant_id=@tenant AND si.company_id=@company AND si.document_id=d.id
          WHERE l.sale_line_group IS NOT NULL AND (@party IS NULL OR si.customer_id=@party)
          UNION ALL
          SELECT d.currency_code,l.item_id,l.sku,l.item_name,-crl.credit_amount
          FROM period_docs d JOIN customer_return_lines crl ON crl.tenant_id=@tenant AND crl.company_id=@company AND crl.return_id=d.id
          JOIN document_lines l ON l.tenant_id=@tenant AND l.company_id=@company AND l.id=crl.sale_line_id
          JOIN sales_invoices si ON si.tenant_id=@tenant AND si.company_id=@company AND si.document_id=crl.sale_id
          WHERE @party IS NULL OR si.customer_id=@party
        )
        """;

    private const string ProductSales = ProductFacts + """

        SELECT f.sku SKU,MAX(f.item_name) Product,f.item_id AS product_image_item,COALESCE(c.name,'Uncategorized') 'Current category',
          f.currency_code Currency,SUM(f.net) 'Net sales'
        FROM product_facts f JOIN items i ON i.tenant_id=@tenant AND i.company_id=@company AND i.id=f.item_id
        LEFT JOIN item_categories c ON c.tenant_id=@tenant AND c.company_id=@company AND c.id=i.category_id
        WHERE (@product IS NULL OR f.item_id=@product) AND (@category IS NULL OR i.category_id=@category)
        GROUP BY f.item_id,f.sku,c.name,f.currency_code ORDER BY SUM(f.net) DESC,f.item_id,f.sku,f.currency_code
        """;

    private const string PaymentsReport = """
        SELECT p.method Method,d.currency_code Currency,SUM(IF(p.direction='IN',p.amount,0)) Incoming,
          SUM(IF(p.direction='REFUND',p.amount,0)) Refunds,SUM(IF(p.direction='IN',p.amount,-p.amount)) 'Net received'
        FROM scoped_docs d JOIN payments p ON p.tenant_id=@tenant AND p.company_id=@company AND p.sale_id=d.id
        JOIN sales_invoices si ON si.tenant_id=@tenant AND si.company_id=@company AND si.document_id=d.id
        WHERE p.posted_at>=@utcStart AND p.posted_at<@utcEnd AND (@party IS NULL OR si.customer_id=@party)
        GROUP BY p.method,d.currency_code ORDER BY p.method,d.currency_code
        """;

    private const string OutstandingReport = """
        , returns_by_sale AS (
          SELECT cr.sale_id,SUM(rd.operational_total) credit FROM customer_returns cr
          JOIN documents rd ON rd.tenant_id=cr.tenant_id AND rd.company_id=cr.company_id AND rd.id=cr.document_id
          WHERE cr.tenant_id=@tenant AND cr.company_id=@company GROUP BY cr.sale_id
        ), paid_by_sale AS (
          SELECT sale_id,SUM(IF(direction='IN',amount,-amount)) paid FROM payments
          WHERE tenant_id=@tenant AND company_id=@company GROUP BY sale_id
        ), balances AS (
          SELECT d.id,d.document_number,d.business_date,d.outlet,d.currency_code,si.customer_name,d.operational_total total,
            COALESCE(r.credit,0) credit,COALESCE(p.paid,0) paid,
            d.operational_total-COALESCE(r.credit,0)-COALESCE(p.paid,0) outstanding
          FROM scoped_docs d JOIN sales_invoices si ON si.tenant_id=@tenant AND si.company_id=@company AND si.document_id=d.id
          LEFT JOIN returns_by_sale r ON r.sale_id=d.id LEFT JOIN paid_by_sale p ON p.sale_id=d.id
          WHERE @party IS NULL OR si.customer_id=@party
        )
        """;

    private const string MarginReport = """
        , costs AS (
          SELECT e.document_id,-SUM(e.value_delta) cost FROM commercial c
          JOIN stock_entries e ON e.tenant_id=@tenant AND e.company_id=@company AND e.document_id=c.id
          GROUP BY e.document_id
        )
        SELECT c.currency_code Currency,SUM(c.sales-c.credit) 'Net sales',SUM(COALESCE(k.cost,0)) 'Net carried issue cost',
          SUM(c.sales-c.credit-COALESCE(k.cost,0)) 'Operational merchandise margin estimate'
        FROM commercial c LEFT JOIN costs k ON k.document_id=c.id
        GROUP BY c.currency_code ORDER BY c.currency_code
        """;

    private const string InventoryFacts = """
        , buckets AS (
          SELECT k.id,k.item_id,k.warehouse_id,a.outlet,a.name warehouse,k.stock_condition,b.on_hand_base,b.operational_value,
             l.lot_code,l.manufactured_on,l.expires_on,l.is_blocked,
             COALESCE((SELECT SUM(r.reserved_quantity-r.consumed_quantity-r.released_quantity)
               FROM stock_reservations r WHERE r.tenant_id=@tenant AND r.company_id=@company AND r.bucket_id=k.id),0) reserved
          FROM authorized a JOIN stock_buckets k ON k.tenant_id=@tenant AND k.company_id=@company AND k.warehouse_id=a.id
          JOIN stock_balances b ON b.tenant_id=@tenant AND b.company_id=@company AND b.bucket_id=k.id
          JOIN lots l ON l.tenant_id=@tenant AND l.company_id=@company AND l.id=k.lot_id
          WHERE b.on_hand_base>0
        ), eligible AS (
          SELECT *,IF(stock_condition='AVAILABLE' AND NOT is_blocked AND (expires_on IS NULL OR expires_on>=@today),
                  on_hand_base-reserved,0) available
          FROM buckets
        )
        """;

    private const string ItemFilter = """
        (@product IS NULL OR i.id=@product) AND (@category IS NULL OR i.category_id=@category)
        AND (@search IS NULL OR LOCATE(@search,i.sku)>0 OR LOCATE(@search,i.name)>0)
        """;

    private const string InventoryReport = """
        SELECT k.outlet Outlet,k.warehouse Warehouse,i.sku SKU,i.name Product,i.id AS product_image_item,u.code Unit,k.lot_code Lot,
          k.manufactured_on Manufactured,k.expires_on Expiry,k.stock_condition 'Condition',
          IF(k.is_blocked,'Yes','No') Blocked,IF(k.expires_on<@today,'Yes','No') Expired,
          k.on_hand_base 'Physical on hand',k.reserved Reserved,k.available Available
        """;

    private const string InventoryFrom = """
        FROM eligible k JOIN items i ON i.tenant_id=@tenant AND i.company_id=@company AND i.id=k.item_id
        JOIN units u ON u.tenant_id=@tenant AND u.company_id=@company AND u.id=i.base_unit_id
        WHERE
        """;

    private const string OutOfStock = """
        SELECT a.outlet Outlet,a.name Warehouse,i.sku SKU,i.name Product,i.id AS product_image_item,u.code Unit
        FROM authorized a CROSS JOIN items i
        JOIN units u ON u.tenant_id=i.tenant_id AND u.company_id=i.company_id AND u.id=i.base_unit_id
        WHERE i.tenant_id=@tenant AND i.company_id=@company AND i.is_active=1 AND i.sale_enabled=1
          AND NOT EXISTS (SELECT 1 FROM eligible k WHERE k.warehouse_id=a.id AND k.item_id=i.id AND k.available>0)
          AND
        """;

    private static DateTime UtcBoundary(DateOnly date, TimeZoneInfo zone)
    {
        var local = date.ToDateTime(TimeOnly.MinValue);
        while (zone.IsInvalidTime(local)) local = local.AddMinutes(1);
        if (zone.IsAmbiguousTime(local))
            return new DateTimeOffset(local, zone.GetAmbiguousTimeOffsets(local).Max()).UtcDateTime;
        return TimeZoneInfo.ConvertTimeToUtc(local, zone);
    }

    public Task<BusinessReport> ReportAsync(SessionData session, string key, ReportFilter filter, bool export, CancellationToken ct) =>
        InScope(session, key is "margins" or "audit" or "reconciliation", async s =>
        {
            if (!settings.PosEnabled)
                throw new AppFailure(503, "REPORTS_DISABLED", "Reports require the operational POS schema.");
            if (s.Member.Role == MembershipRoles.Cashier)
                throw new AppFailure(403, "FORBIDDEN", "Reports are restricted to business operators.");
            var business = await Business(s);
            var zoneId = (string)(await s.Scalar("SELECT timezone FROM companies WHERE tenant_id=@tenant AND id=@company") ?? throw Missing());
            var zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId);
            var from = filter.From ?? business.Today.AddDays(-6);
            var to = filter.To ?? business.Today;
            var horizon = filter.Horizon ?? 30;
            var page = filter.Page ?? 1;
            if (from.Year < 1000 || to < from || to.DayNumber - from.DayNumber > 365 || to.Year >= 9999 ||
                horizon is not (7 or 30 or 60 or 90) || page is < 1 or > 10000 ||
                filter.Group is not (null or "day" or "week" or "month"))
                throw Invalid("Use an inclusive date range of at most 366 days and a supported report filter.");

            var tables = new Dictionary<string, ReportTable>();
            var args = new (string, object?)[]
            {
                ("from", from), ("to", to), ("today", business.Today), ("horizon", business.Today.AddDays(horizon)),
                ("utcStart", UtcBoundary(from, zone)), ("utcEnd", UtcBoundary(to.AddDays(1), zone)),
                ("outlet", filter.Outlet), ("warehouse", filter.Warehouse), ("product", filter.Product),
                ("category", filter.Category), ("party", filter.Party), ("search", Clean(filter.Search, 120)),
                ("actorFilter", filter.Actor), ("action", Clean(filter.Action, 64)), ("entity", Clean(filter.Entity, 40))
            };

            async Task Add(string label, string query, int? dashboardLimit = null)
            {
                if (export && !string.Equals(label, filter.Section, StringComparison.Ordinal)) return;
                var limit = export ? ReportExportLimit : dashboardLimit ?? ReportPageSize;
                await using var command = Sql.Command(s.Connection, s.Transaction,
                    ReportScope + " " + query + " LIMIT @limit OFFSET @offset",
                    [("tenant", s.Member.TenantId), ("company", s.Member.CompanyId), ("actor", s.Member.Id),
                    ("admin", s.Admin), ("branch", s.Session.Session.SelectedBranchId),
                    ("limit", limit + 1), ("offset", export || dashboardLimit is not null ? 0 : (page - 1) * ReportPageSize),
                    ..args]);
                await using var reader = await command.ExecuteReaderAsync(ct);
                var fields = Enumerable.Range(0, reader.FieldCount).ToArray();
                var imageField = fields.Where(i => reader.GetName(i) == "product_image_item").Select(i => (int?)i).SingleOrDefault();
                var visible = fields.Where(i => i != imageField).ToArray();
                var columns = visible.Select(reader.GetName).ToArray();
                var productIds = imageField is not null && !export ? new List<string?>() : null;
                var rows = new List<string?[]>();
                while (rows.Count <= limit && await reader.ReadAsync(ct))
                {
                    var cells = new string?[columns.Length];
                    for (var i = 0; i < cells.Length; i++)
                        cells[i] = reader.GetValue(visible[i]) switch
                        {
                            DBNull => null,
                            DateTime date => date.ToString(reader.GetDataTypeName(visible[i]) == "DATE" ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm:ss.ffffff", CultureInfo.InvariantCulture),
                            decimal number => number.ToString("0.############################", CultureInfo.InvariantCulture),
                            var value => Convert.ToString(value, CultureInfo.InvariantCulture)
                        };
                    rows.Add(cells);
                    if (imageField is { } ordinal && productIds is not null)
                        productIds.Add(reader.IsDBNull(ordinal) ? null : reader.GetUInt64(ordinal).ToString(CultureInfo.InvariantCulture));
                }
                var more = rows.Count > limit;
                if (export && more)
                    throw Invalid("This export exceeds 10,000 rows. Narrow the filters or select a single report section.");
                if (more)
                {
                    rows.RemoveAt(limit);
                    productIds?.RemoveAt(limit);
                }
                tables.Add(label, new(columns, rows, more) { ProductIds = productIds });
            }

            var period = filter.Group switch
            {
                "month" => "DATE_FORMAT(business_date,'%Y-%m')",
                "week" => "DATE_SUB(business_date,INTERVAL WEEKDAY(business_date) DAY)",
                _ => "business_date"
            };
            var stock = InventoryFacts + " " + InventoryReport + (s.Admin ? ",k.operational_value 'Operational carried value' " : " ")
                + InventoryFrom + " " + ItemFilter;
            if (key is "dashboard" or "sales")
            {
                await Add("Period sales", SalesFacts + " SELECT " + SalesAmounts + " FROM commercial GROUP BY currency_code ORDER BY currency_code");
                await Add("Sales trend", SalesFacts + $" SELECT {period} Period," + SalesAmounts +
                    " FROM commercial GROUP BY Period,currency_code ORDER BY Period,currency_code", key == "dashboard" ? 366 : null);
                await Add("Outlet sales", SalesFacts + " SELECT outlet Outlet," + SalesAmounts +
                    " FROM commercial GROUP BY branch_id,outlet,currency_code ORDER BY branch_id,currency_code", key == "dashboard" ? 15 : null);
                await Add("Product sales", ProductSales, key == "dashboard" ? 10 : null);
                if (key == "sales")
                {
                    var categorySummary = ProductFacts + " " + """
                        SELECT COALESCE(c.name,'Uncategorized') Category,f.currency_code Currency,SUM(f.net) 'Net sales'
                        FROM product_facts f JOIN items i ON i.tenant_id=@tenant AND i.company_id=@company AND i.id=f.item_id
                        LEFT JOIN item_categories c ON c.tenant_id=@tenant AND c.company_id=@company AND c.id=i.category_id
                        WHERE (@product IS NULL OR f.item_id=@product) AND (@category IS NULL OR i.category_id=@category)
                        GROUP BY c.id,c.name,f.currency_code ORDER BY c.id,f.currency_code
                        """;
                    await Add("Category sales (current catalogue)", categorySummary);
                    await Add("Sale and return documents", SaleDocuments);
                }
                if (key == "dashboard") await Add("Today’s net sales", TodaySales);
            }
            if (key is "dashboard" or "payments")
            {
                await Add("Payments and refunds during period", PaymentsReport);
                if (key == "dashboard") await Add("Current amounts owed and credit", OutstandingReport + """
                    SELECT currency_code Currency,SUM(GREATEST(outstanding,0)) Owed,
                      SUM(GREATEST(-outstanding,0)) 'Credit awaiting resolution'
                    FROM balances GROUP BY currency_code ORDER BY currency_code
                    """);
                else await Add("Current sale balances", OutstandingReport + """
                    SELECT document_number Document,id 'Sale ID',business_date 'Business date',outlet Outlet,customer_name Customer,
                      currency_code Currency,total 'Original total',credit Returns,paid 'Net paid',outstanding Outstanding,
                      CASE WHEN outstanding<0 THEN 'Credit awaiting resolution' WHEN outstanding=0 THEN 'Settled'
                           WHEN paid=0 THEN 'Unpaid' ELSE 'Partially paid' END Status
                    FROM balances WHERE (@search IS NULL OR LOCATE(@search,document_number)>0 OR LOCATE(@search,customer_name)>0)
                    ORDER BY id DESC
                    """);
            }
            if (key is "dashboard" or "inventory")
            {
                if (key == "inventory") await Add("Current inventory", stock + " ORDER BY k.id");
                await Add("Current expiry alerts", stock + " AND k.expires_on<=@horizon ORDER BY k.expires_on,k.id", key == "dashboard" ? 12 : null);
                await Add("Currently out of stock", InventoryFacts + " " + OutOfStock + " " + ItemFilter + " ORDER BY a.id,i.id",
                    key == "dashboard" ? 12 : null);
            }
            if (key == "stock-operations")
            {
                await Add("Stock movements", MovementReport);
                await Add("Stock counts and variances", CountReport(s.Admin));
            }
            if (key is "dashboard" or "stock-operations")
                await Add(key == "dashboard" ? "Pending transfers" : "Transfer progress", TransferReport(key == "dashboard"), key == "dashboard" ? 12 : null);
            if (key == "purchasing")
            {
                await Add("Goods receipts", ReceiptReport(s.Admin));
                await Add("Receiving totals by supplier and product", ReceiptTotals(s.Admin));
            }
            if (key is "dashboard" or "manufacturing")
                await Add(key == "dashboard" ? "Recent production" : "Production outputs and materials",
                    ManufacturingReport(s.Admin, key == "dashboard"), key == "dashboard" ? 10 : null);
            if (key == "margins") await Add("Operational merchandise margin", SalesFacts + " " + MarginReport);
            if (key is "audit" || (key == "dashboard" && s.Admin)) await Add("Business activity", AuditReport, key == "dashboard" ? 10 : null);
            if (key == "reconciliation")
            {
                if (export || filter.Outlet is not null || filter.Warehouse is not null)
                    throw Invalid("Reconciliation uses the workspace outlet selection and is available on screen.");
                var findings = (await BalanceDifferences(s, null, null))
                    .Select(x => new StockOperationDifference("LEDGER", x.BucketId))
                    .Concat(await ProductionDifferences(s)).Concat(await PosDifferences(s))
                    .Select(x => new string?[] { x.Kind, x.Id.ToString(CultureInfo.InvariantCulture) }).ToArray();
                tables.Add("Reconciliation findings (bounded preview)", new(["Kind", "Reference"], findings, false));
            }
            if (tables.Count == 0) throw Missing();
            return new BusinessReport(from, to, business.Today, business.Currency, zoneId, s.Now, tables);
        }, ct, IsolationLevel.RepeatableRead);
}
