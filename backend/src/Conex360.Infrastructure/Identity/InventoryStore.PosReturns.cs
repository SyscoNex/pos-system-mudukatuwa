using System.Security.Cryptography;
using Conex360.Application.Identity;
using Conex360.Application.Inventory;
using Conex360.Domain.Catalog;
using Conex360.Domain.Identity;
using Conex360.Domain.Inventory;

namespace Conex360.Infrastructure.Identity;

public sealed partial class InventoryStore
{
    private static async Task CheckRefund(Scope s, SaleDetail sale, ulong returnId, decimal amount)
    {
        var source = sale.Returns.FirstOrDefault(x => x.Id == returnId) ?? throw Missing();
        var refunded = Convert.ToDecimal(await s.Scalar("""
            SELECT COALESCE(SUM(amount),0) FROM payments
            WHERE tenant_id=@tenant AND company_id=@company AND sale_id=@sale AND return_id=@return
            """, ("sale", sale.Sale.Id), ("return", returnId)));
        if (amount > source.Credit - refunded || amount > sale.Paid || amount > -sale.Outstanding)
            throw Conflict("The refund exceeds the remaining return credit or the amount received.");
    }

    public Task<SaleDetail> PayAsync(SessionData session, ulong id, PaymentCommand input, string correlation, CancellationToken ct) =>
        Pos(session, input.ReturnId.HasValue, async s =>
        {
            if (input.OperationId == Guid.Empty || input.Payment is null) throw Invalid("Provide an operation ID and payment.");
            var sale = await ReadSale(s, id);
            var hash = OperationHash(id, input);
            var replay = await s.One("""
                SELECT request_hash FROM payments WHERE tenant_id=@tenant AND company_id=@company
                  AND actor_membership_id=@actor AND operation_key=@key
                """, r => (byte[])r[0], ("key", input.OperationId));
            if (replay is not null)
            {
                if (!CryptographicOperations.FixedTimeEquals(replay, hash))
                    throw Conflict("The operation ID was already used with different input.");
                return sale;
            }
            var payment = CheckPayment(input.Payment, sale.MinorUnits, input.ReturnId.HasValue);
            string? reason = null;
            if (input.ReturnId is { } returnId)
            {
                reason = Clean(input.Reason, 200) ?? throw Invalid("Enter a refund reason.");
                await CheckRefund(s, sale, returnId, payment.Amount);
            }
            else if (payment.Amount > sale.Outstanding)
                throw Conflict("The payment exceeds the outstanding balance.");
            var paymentId = await AppendPayment(s, id, input.ReturnId, payment, reason, input.OperationId, hash);
            await IdentityStore.Audit(s.Connection, s.Transaction, s.Member, input.ReturnId is null ? "SALE_PAYMENT" : "SALE_REFUND",
                "PAYMENT", paymentId, "Manually confirmed payment record", s.Now, correlation, s.Ct);
            return await ReadSale(s, id);
        }, ct);

    private sealed record ReturnAllocation(ulong Issue, ulong SaleLine, StockUnit Unit, StockLot Lot, string Condition,
        decimal Entered, decimal Quantity, decimal Value, decimal Credit);

    private static async Task<ReturnAllocation> PlanReturn(Scope s, ulong sale, ReturnLineInput input, byte minor,
        DateOnly today)
    {
        var source = await s.One("""
            SELECT l.id,l.item_unit_id,l.item_id,l.sku,l.item_name,l.unit_code,l.unit_name,l.conversion_factor,
                u.is_discrete,l.lot_id,l.lot_code,l.supplier_lot,l.manufactured_on,l.expires_on,lot.is_blocked,
                l.entered_quantity,-e.quantity_base,-e.value_delta,l.sale_net
            FROM stock_entries e JOIN document_lines l ON l.tenant_id=e.tenant_id AND l.company_id=e.company_id AND l.id=e.line_id
            JOIN lots lot ON lot.tenant_id=l.tenant_id AND lot.company_id=l.company_id AND lot.item_id=l.item_id AND lot.id=l.lot_id
            JOIN items i ON i.tenant_id=l.tenant_id AND i.company_id=l.company_id AND i.id=l.item_id
            JOIN units u ON u.tenant_id=i.tenant_id AND u.company_id=i.company_id AND u.id=i.base_unit_id
            WHERE e.tenant_id=@tenant AND e.company_id=@company AND e.document_id=@sale AND e.id=@issue
                AND e.quantity_base<0 AND l.sale_line_group IS NOT NULL
            """, r => new
        {
            Line = r.GetUInt64(0),
            Unit = new StockUnit(r.GetUInt64(1), r.GetUInt64(2), r.GetString(3), r.GetString(4), r.GetString(5),
                r.GetString(6), r.GetDecimal(7), false, r.GetBoolean(8)),
            Lot = new StockLot(r.GetUInt64(9), r.GetString(10), Sql.Text(r, "supplier_lot"), Day(r, "manufactured_on"),
                Day(r, "expires_on"), r.GetBoolean(14)),
            Entered = r.GetDecimal(15),
            Quantity = r.GetDecimal(16),
            Cost = r.GetDecimal(17),
            Net = r.GetDecimal(18)
        }, ("sale", sale), ("issue", input.IssueId)) ?? throw Missing();
        var used = await s.One("""
            SELECT COALESCE(SUM(e.quantity_base),0),COALESCE(SUM(e.value_delta),0),COALESCE(SUM(cr.credit_amount),0)
            FROM customer_return_lines cr JOIN stock_entries e ON e.tenant_id=cr.tenant_id
              AND e.company_id=cr.company_id AND e.id=cr.return_entry_id
            WHERE cr.tenant_id=@tenant AND cr.company_id=@company AND cr.issue_entry_id=@issue
            """, r => new { Quantity = r.GetDecimal(0), Value = r.GetDecimal(1), Credit = r.GetDecimal(2) }, ("issue", input.IssueId))!;
        var remaining = source.Quantity - used!.Quantity;
        var quantity = input.BaseQuantity;
        if (!CatalogNumbers.Fits(quantity, 9) || quantity <= 0 || (source.Unit.BaseDiscrete && quantity != decimal.Truncate(quantity)))
            throw Invalid("Enter a positive return quantity in valid base units.");
        if (quantity > remaining) throw Conflict("The return exceeds the quantity remaining on the original issue.");
        var condition = input.Condition ?? "HOLD";
        if (condition is not ("AVAILABLE" or "HOLD" or "DAMAGED") || (condition == "AVAILABLE" && !Eligible(source.Lot, today)))
            throw Invalid("Choose HOLD or DAMAGED for expired or blocked returned stock.");
        return new(input.IssueId, source.Line, source.Unit, source.Lot, condition, source.Entered, quantity,
            Carry(quantity, remaining, source.Cost - used.Value),
            PosMath.Apportion(source.Net - used.Credit, quantity, remaining, minor));
    }

    public Task<SaleDetail> ReturnAsync(SessionData session, ulong id, ReturnInput input, string correlation, CancellationToken ct) =>
        Pos(session, true, async s =>
        {
            if (input.Lines is null || input.Lines.Count is < 1 or > 100 || input.Lines.Any(x => x is null) ||
                input.Lines.Select(x => x.IssueId).Distinct().Count() != input.Lines.Count)
                throw Invalid("Enter unique original issues and positive quantities, at most 100 per return.");
            var reason = Clean(input.Reason, 200) ?? throw Invalid("Enter a return reason.");
            var warehouse = await Ordinary(s, Convert.ToUInt64(await s.Scalar(
                "SELECT w.id " + SaleSource + WarehouseAccess + " AND d.id=@id", ("id", id)) ?? throw Missing()));
            var hash = OperationHash(id, input);
            var replay = await OperationReplay(s, ReturnCommand, input.OperationId, hash);
            if (replay is not null) return await ReadSale(s, id);
            await RequireUnfrozen(s, warehouse.Id);
            var sale = await ReadSale(s, id);
            var today = (await Business(s)).Today;
            var allocations = new List<ReturnAllocation>();
            foreach (var line in input.Lines) allocations.Add(await PlanReturn(s, id, line, sale.MinorUnits, today));
            var total = allocations.Sum(x => x.Credit);
            var doc = await Document(s, warehouse, ReturnCommand, null, total);
            await s.Execute("""
                INSERT INTO customer_returns(tenant_id,company_id,document_id,warehouse_id,sale_id,reason)
                VALUES(@tenant,@company,@return,@warehouse,@sale,@reason)
                """, ("return", doc.Id), ("warehouse", warehouse.Id), ("sale", id), ("reason", reason));
            var index = 0;
            foreach (var row in allocations)
            {
                var bucket = await LocateBucket(s, warehouse.Id, row.Unit.ItemId, row.Lot, row.Condition);
                var line = await MakeLine(s, doc.Id, warehouse.Id, ++index, row.Unit, row.Lot, row.Condition, row.Entered,
                    row.Quantity, row.Value);
                var entry = await WriteMovement(s, doc.Id, line, bucket, warehouse.Id, row.Unit.ItemId, row.Lot.Id,
                    row.Condition, row.Quantity, row.Value);
                await s.Execute("""
                    INSERT INTO customer_return_lines(tenant_id,company_id,return_id,return_line_id,return_entry_id,
                       sale_id,sale_line_id,issue_entry_id,warehouse_id,item_id,lot_id,credit_amount)
                    VALUES(@tenant,@company,@return,@line,@entry,@sale,@saleLine,@issue,@warehouse,@item,@lot,@credit)
                    """, ("return", doc.Id), ("line", line), ("entry", entry), ("sale", id), ("saleLine", row.SaleLine),
                    ("issue", row.Issue), ("warehouse", warehouse.Id), ("item", row.Unit.ItemId), ("lot", row.Lot.Id), ("credit", row.Credit));
            }
            if (input.Refund is not null)
            {
                var refund = CheckPayment(input.Refund, sale.MinorUnits, refund: true);
                await CheckRefund(s, await ReadSale(s, id), doc.Id, refund.Amount);
                await AppendPayment(s, id, doc.Id, refund, reason);
            }
            await CompleteOperation(s, doc, ReturnCommand, input.OperationId, hash, "Original-sale return", correlation);
            return await ReadSale(s, id);
        }, ct);
}
