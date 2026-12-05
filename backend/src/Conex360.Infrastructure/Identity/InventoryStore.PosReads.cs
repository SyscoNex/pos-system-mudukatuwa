using Conex360.Application.Identity;
using Conex360.Application.Inventory;
using Conex360.Domain.Identity;
using MySqlConnector;

namespace Conex360.Infrastructure.Identity;

public sealed partial class InventoryStore
{
    private const string SaleSource = """
        FROM sales_invoices si
        JOIN documents d ON d.tenant_id=si.tenant_id AND d.company_id=si.company_id AND d.id=si.document_id
        JOIN warehouses w ON w.tenant_id=si.tenant_id AND w.company_id=si.company_id AND w.id=si.warehouse_id
        WHERE
        """;

    private static SaleSummary ReadSaleSummary(MySqlDataReader r) =>
        new(r.GetUInt64(0), r.GetString(1), DateOnly.FromDateTime(r.GetDateTime(2)),
            r.GetString(3), r.GetString(4), r.GetDecimal(5));

    private static async Task<SaleDetail> ReadSale(Scope s, ulong id, bool original = false)
    {
        var header = await s.One("""
            SELECT d.id,d.document_number,d.business_date,d.warehouse_name,d.currency_code,d.operational_total,
                   d.currency_minor_units,si.business_name,si.business_phone,si.business_address,si.outlet_name,si.outlet_address,
                   si.customer_name,si.gross_total
            """ + " " + SaleSource + WarehouseAccess + " AND d.id=@id", r => new
        {
            Summary = ReadSaleSummary(r),
            Minor = r.GetByte(6),
            Name = r.GetString(7),
            Phone = Sql.Text(r, "business_phone"),
            Address = Sql.Text(r, "business_address"),
            Outlet = r.GetString(10),
            OutletAddress = Sql.Text(r, "outlet_address"),
            Customer = Sql.Text(r, "customer_name"),
            Gross = r.GetDecimal(13)
        }, ("id", id)) ?? throw Missing();
        var lines = await s.List("""
            SELECT sku,item_name,unit_name,entered_quantity,SUM(base_quantity),selling_unit_price,
                   SUM(sale_gross),SUM(sale_gross-sale_net),SUM(sale_net),item_id
            FROM document_lines WHERE tenant_id=@tenant AND company_id=@company AND document_id=@id AND sale_line_group IS NOT NULL
            GROUP BY sale_line_group,item_id,sku,item_name,unit_name,entered_quantity,selling_unit_price ORDER BY sale_line_group
            """, r => new SaleQuoteLine(r.GetString(0), r.GetString(1), r.GetString(2), r.GetDecimal(3), r.GetDecimal(4),
                r.GetDecimal(5), r.GetDecimal(6), r.GetDecimal(7), r.GetDecimal(8))
        { ItemId = r.GetUInt64(9) }, ("id", id));
        var payments = await s.List("""
            SELECT id,method,direction,amount,cash_tender,cash_change,return_id,posted_at,
                   (direction='IN' AND operation_key IS NULL)
            FROM payments WHERE tenant_id=@tenant AND company_id=@company AND sale_id=@id
              AND (@original=0 OR (direction='IN' AND operation_key IS NULL)) ORDER BY id
            """, r => new SalePayment(r.GetUInt64(0), r.GetString(1), r.GetString(2), r.GetDecimal(3),
                r.IsDBNull(4) ? null : r.GetDecimal(4), r.IsDBNull(5) ? null : r.GetDecimal(5),
                r.IsDBNull(6) ? null : r.GetUInt64(6), r.GetBoolean(8), r.GetDateTime(7)), ("id", id), ("original", original));
        IReadOnlyList<SaleReturn> returns = original ? [] : await s.List("""
            SELECT d.id,d.document_number,d.operational_total FROM customer_returns cr JOIN documents d
              ON d.tenant_id=cr.tenant_id AND d.company_id=cr.company_id AND d.id=cr.document_id
            WHERE cr.tenant_id=@tenant AND cr.company_id=@company AND cr.sale_id=@id ORDER BY d.id
            """, r => new SaleReturn(r.GetUInt64(0), r.GetString(1), r.GetDecimal(2)), ("id", id));
        IReadOnlyList<SaleIssue> issues = original || !s.Admin ? [] : await s.List("""
            SELECT e.id,l.sku,l.lot_code,-e.quantity_base,-e.quantity_base-COALESCE((
              SELECT SUM(re.quantity_base) FROM customer_return_lines cr JOIN stock_entries re ON re.tenant_id=cr.tenant_id
                AND re.company_id=cr.company_id AND re.id=cr.return_entry_id
              WHERE cr.tenant_id=e.tenant_id AND cr.company_id=e.company_id AND issue_entry_id=e.id),0),l.sale_net
            FROM stock_entries e JOIN document_lines l ON l.tenant_id=e.tenant_id AND l.company_id=e.company_id AND l.id=e.line_id
            WHERE e.tenant_id=@tenant AND e.company_id=@company AND e.document_id=@id AND e.quantity_base<0 ORDER BY e.id
            """, r => new SaleIssue(r.GetUInt64(0), r.GetString(1), r.GetString(2), r.GetDecimal(3), r.GetDecimal(4), r.GetDecimal(5)), ("id", id));
        var paid = payments.Sum(x => x.Direction == "IN" ? x.Amount : -x.Amount);
        return new(header.Summary, header.Minor, header.Name, header.Phone, header.Address, header.Outlet, header.OutletAddress,
            header.Customer, header.Gross, header.Gross - header.Summary.Total, paid,
            header.Summary.Total - returns.Sum(x => x.Credit) - paid, lines, payments, returns, issues);
    }

    public Task<SaleDetail> SaleAsync(SessionData session, ulong id, CancellationToken ct) =>
        Pos(session, false, s => ReadSale(s, id), ct);

    public Task<IReadOnlyList<SaleSummary>> SalesAsync(SessionData session, string? search, ulong? before, CancellationToken ct) =>
        Pos(session, false, s => s.List("""
            SELECT d.id,d.document_number,d.business_date,d.warehouse_name,d.currency_code,d.operational_total
            """ + " " + SaleSource + WarehouseAccess + """
             AND (@before IS NULL OR d.id<@before)
             AND (@search IS NULL OR LOCATE(@search,d.document_number)>0) ORDER BY d.id DESC LIMIT 100
            """, ReadSaleSummary, ("search", Clean(search, 100)), ("before", before)), ct);

    public Task<SaleDetail> ReprintAsync(SessionData session, ulong id, string correlation, CancellationToken ct) =>
        Pos(session, false, async s =>
        {
            var receipt = await ReadSale(s, id, original: true);
            await IdentityStore.Audit(s.Connection, s.Transaction, s.Member, "SALE_REPRINT", "DOCUMENT", id,
                "Original receipt reprint", s.Now, correlation, s.Ct);
            return receipt;
        }, ct);

    private static Task<object?> HasOutlet(Scope s) => s.Scalar(
        "SELECT 1 FROM warehouses w WHERE " + WarehouseAccess + " AND w.is_active=1 LIMIT 1");

    private const string CustomerSelect = """
        SELECT id,code,name,phone,email,address,is_active,is_supplier,row_version
        FROM parties WHERE tenant_id=@tenant AND company_id=@company
        """;

    private static PosCustomer ReadCustomer(MySqlDataReader r) => new(r.GetUInt64(0), r.GetString(1), r.GetString(2),
        Sql.Text(r, "phone"), Sql.Text(r, "email"), Sql.Text(r, "address"), r.GetBoolean(6), r.GetBoolean(7), r.GetUInt64(8));

    public Task<IReadOnlyList<PosCustomer>> CustomersAsync(SessionData session, string? search, bool includeInactive, CancellationToken ct) =>
        Pos(session, false, async s =>
        {
            if (!s.Admin && await HasOutlet(s) is null) throw Missing();
            return await s.List(CustomerSelect + """
                 AND is_customer=1 AND (@inactive=1 OR is_active=1)
                 AND (@search IS NULL OR LOCATE(@search,code)>0 OR LOCATE(@search,name)>0)
                 ORDER BY name,id LIMIT 100
                """, ReadCustomer, ("inactive", includeInactive && s.Admin), ("search", Clean(search, 100)));
        }, ct);

    public Task<PosCustomer> SaveCustomerAsync(SessionData session, ulong? id, CustomerInput input, string correlation, CancellationToken ct) =>
        Pos(session, false, async s =>
        {
            if (!s.Admin && await HasOutlet(s) is null) throw Missing();
            if (id is not null && input.SupplierId is not null) throw Invalid("Select either an existing customer or a supplier to extend.");
            var target = id ?? input.SupplierId;
            var old = target is null ? null : await s.One(CustomerSelect +
                " AND id=@id AND ((@supplier=1 AND is_supplier=1 AND is_customer=0) OR (@supplier=0 AND is_customer=1))",
                ReadCustomer, ("id", target), ("supplier", input.SupplierId.HasValue)) ?? throw Missing();
            if (!s.Admin && (input.SupplierId is not null || old?.SharedSupplier == true || !input.Active || old?.Active == false))
                throw new AppFailure(403, "FORBIDDEN", "Only Administrators may change shared or inactive customer records.");
            var code = Clean(input.Code, 60)?.ToUpperInvariant() ?? throw Invalid("Enter a customer code.");
            if (code.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_' or '.')))
                throw Invalid("Use letters, digits, dashes, periods or underscores in the customer code.");
            if (!s.Admin && old is not null && code != old.Code)
                throw new AppFailure(403, "FORBIDDEN", "Only Administrators may change a customer code.");
            if (old is not null && input.Version != old.Version) throw Conflict("The customer was edited. Reload before saving.");
            var name = Clean(input.Name, 200) ?? throw Invalid("Enter a customer name.");
            var email = Clean(input.Email, 254);
            if (email is not null && !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(email))
                throw Invalid("Enter a valid email address.");
            if (await s.Scalar("""
                SELECT 1 FROM parties WHERE tenant_id=@tenant AND company_id=@company AND code=@code AND (@id IS NULL OR id<>@id)
                """, ("code", code), ("id", target)) is not null) throw Conflict("That party code is already in use.");
            (string, object?)[] fields = [("code", code), ("name", name), ("phone", Clean(input.Phone, 50)),
                ("email", email), ("address", Clean(input.Address, 700)), ("active", input.Active), ("now", s.Now)];
            if (target is null)
                target = await s.Insert("""
                    INSERT INTO parties(tenant_id,company_id,code,name,phone,email,address,is_active,is_customer,is_supplier,created_at,updated_at)
                    VALUES(@tenant,@company,@code,@name,@phone,@email,@address,@active,1,0,@now,@now)
                    """, fields);
            else
                await s.Execute("""
                    UPDATE parties SET code=@code,name=@name,phone=@phone,email=@email,address=@address,is_active=@active,
                        is_customer=1,updated_at=@now,row_version=row_version+1
                    WHERE tenant_id=@tenant AND company_id=@company AND id=@id
                    """, [.. fields, ("id", target)]);
            await IdentityStore.Audit(s.Connection, s.Transaction, s.Member, "CUSTOMER_SAVE", "PARTY", target.Value,
                "Customer management", s.Now, correlation, s.Ct);
            return await s.One(CustomerSelect + " AND id=@id", ReadCustomer, ("id", target)) ?? throw Missing();
        }, ct);
}
