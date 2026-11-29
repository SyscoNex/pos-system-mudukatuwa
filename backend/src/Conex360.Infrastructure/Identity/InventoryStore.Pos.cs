using System.Security.Cryptography;
using Conex360.Application.Identity;
using Conex360.Application.Inventory;
using Conex360.Domain.Catalog;
using Conex360.Domain.Identity;
using Conex360.Domain.Inventory;

namespace Conex360.Infrastructure.Identity;

public sealed partial class InventoryStore
{
    private const string SaleCommand = "SALE";
    private const string ReturnCommand = "SALE_RETURN";

    private Task<T> Pos<T>(SessionData session, bool admin, Func<Scope, Task<T>> action, CancellationToken ct) =>
        InScope(session, admin, s =>
        {
            if (!settings.PosEnabled) throw new AppFailure(503, "POS_DISABLED", "Point of sale is not enabled.");
            return action(s);
        }, ct);

    private static T Commercial<T>(Func<T> calculate)
    {
        try { return calculate(); }
        catch (ArgumentException e) { throw Invalid(e.Message); }
    }

    private static decimal Money(decimal value, byte scale)
    {
        if (!PosMath.IsMoney(value, scale)) throw Invalid("Enter a nonnegative amount within currency precision.");
        return value;
    }

    private static decimal Discount(CheckoutDiscount? discount, decimal gross, byte scale)
    {
        if (discount is null) return 0;
        var result = discount.Kind switch
        {
            "FIXED" => Money(discount.Value, scale),
            "PERCENT" => Commercial(() => PosMath.Percent(gross, discount.Value, scale)),
            _ => throw Invalid("Select a fixed or percentage discount.")
        };
        if (result > gross) throw Invalid("A discount exceeds its applicable amount.");
        return result;
    }

    private sealed record SaleAllocation(Bucket Bucket, decimal Quantity, decimal Cost);
    private sealed record PlannedSaleLine(StockUnit Unit, SaleQuoteLine Commercial, string? OverrideReason,
        ulong ItemVersion, ulong UnitVersion, IReadOnlyList<SaleAllocation> Allocations);
    private sealed record SalePlan(SaleQuote Quote, IReadOnlyList<PlannedSaleLine> Lines, string? CustomerName, string? Reason);

    private static async Task<SalePlan> PlanSale(Scope s, Warehouse warehouse, CheckoutCart cart)
    {
        if (cart.Lines is null || cart.Lines.Count is < 1 or > 60 || cart.Lines.Any(x => x is null))
            throw Invalid("Enter between 1 and 60 product lines.");
        var sensitive = cart.Discount is not null || cart.Lines.Any(x => x.Discount is not null || x.OverridePrice.HasValue);
        if (sensitive && !s.Admin) throw new AppFailure(403, "FORBIDDEN", "Only Administrators may discount or override prices.");
        var reason = Clean(cart.DiscountReason, 200);
        if ((cart.Discount is not null || cart.Lines.Any(x => x.Discount is not null)) && reason is null)
            throw Invalid("Enter a reason for the discount.");
        await RequireUnfrozen(s, warehouse.Id);
        var business = await Business(s);
        var customer = cart.CustomerId is { } customerId
            ? await s.One("""
                SELECT name FROM parties WHERE tenant_id=@tenant AND company_id=@company AND id=@id AND is_customer=1 AND is_active=1
                """, r => r.GetString(0), ("id", customerId)) ?? throw Missing()
            : null;
        var plan = new List<PlannedSaleLine>();
        var remaining = new Dictionary<ulong, (decimal Quantity, decimal Value, decimal Reserved)>();
        var candidates = new Dictionary<ulong, IReadOnlyList<Bucket>>();
        var allocations = 0;
        foreach (var line in cart.Lines)
        {
            var configured = await s.One("""
                SELECT i.row_version,iu.row_version,iu.selling_price
                FROM items i JOIN item_units iu ON iu.tenant_id=i.tenant_id AND iu.company_id=i.company_id AND iu.item_id=i.id
                WHERE i.tenant_id=@tenant AND i.company_id=@company AND i.id=@item AND iu.id=@unit AND i.sale_enabled=1
                """, r => new { Item = r.GetUInt64(0), Unit = r.GetUInt64(1), Price = r.IsDBNull(2) ? (decimal?)null : r.GetDecimal(2) },
                ("item", line.ItemId), ("unit", line.ItemUnitId)) ?? throw Missing();
            var unit = await SelectUnit(s, line.ItemId, line.ItemUnitId, configured.Item, configured.Unit);
            if (configured.Price is null) throw Invalid($"Set a selling price for {unit.Sku} in the selected unit.");
            var overrideReason = line.OverridePrice is null ? null : Clean(line.OverrideReason, 200)
                ?? throw Invalid("Enter a reason for each price override.");
            var price = line.OverridePrice ?? configured.Price.Value;
            var quantity = ConvertQuantity(unit, line.Quantity);
            var gross = Commercial(() => PosMath.Gross(line.Quantity, price, business.MinorUnits));
            var discount = Discount(line.Discount, gross, business.MinorUnits);

            if (!candidates.TryGetValue(line.ItemId, out var buckets))
            {
                buckets = await s.List(BucketSelect + """
                     AND k.warehouse_id=@warehouse AND k.item_id=@item AND k.stock_condition='AVAILABLE' AND b.on_hand_base>0
                     AND l.is_blocked=0 AND (l.expires_on IS NULL OR l.expires_on>=@today)
                     AND (l.manufactured_on IS NULL OR l.manufactured_on<=@today)
                     ORDER BY l.expires_on IS NULL,l.expires_on,l.id,k.id FOR UPDATE OF b
                    """, ReadBucket, ("warehouse", warehouse.Id), ("item", line.ItemId), ("today", business.Today));
                candidates.Add(line.ItemId, buckets);
            }

            var issues = new List<SaleAllocation>();
            var needed = quantity;
            foreach (var bucket in buckets)
            {
                if (!remaining.TryGetValue(bucket.Id, out var stock))
                    stock = (bucket.Quantity, bucket.Value, await Reserved(s, bucket.Id));
                var take = Math.Min(needed, stock.Quantity - stock.Reserved);
                if (take <= 0) continue;
                if (unit.BaseDiscrete && take != decimal.Truncate(take))
                    throw Conflict("The selected stock cannot be sold in whole base units.");
                var value = Carry(take, stock.Quantity, stock.Value);
                remaining[bucket.Id] = (stock.Quantity - take, stock.Value - value, stock.Reserved);
                issues.Add(new(bucket, take, value));
                if (++allocations > 500) throw Invalid("Checkout exceeds the supported number of lot allocations.");
                needed -= take;
                if (needed == 0) break;
            }
            if (needed != 0) throw Conflict($"Insufficient eligible unreserved stock for {unit.Sku}.");
            plan.Add(new(unit, new(unit.Sku, unit.ItemName, unit.Name, line.Quantity, quantity, price, gross, discount, gross - discount),
                overrideReason, configured.Item, configured.Unit, issues));
        }

        var subtotal = Money(plan.Sum(x => x.Commercial.Gross), business.MinorUnits);
        var afterLines = plan.Sum(x => x.Commercial.Net);
        var orderDiscount = Discount(cart.Discount, afterLines, business.MinorUnits);
        var discountLeft = orderDiscount;
        var weightLeft = afterLines;
        for (var i = 0; i < plan.Count; i++)
        {
            var line = plan[i];
            var price = line.Commercial;
            var share = PosMath.Apportion(discountLeft, price.Net, weightLeft, business.MinorUnits);
            plan[i] = line with { Commercial = price with { Discount = price.Discount + share, Net = price.Net - share } };
            discountLeft -= share;
            weightLeft -= price.Net;
        }
        var total = afterLines - orderDiscount;
        var quoteId = Convert.ToHexString(OperationHash(warehouse.Id, new
        {
            s.Member.TenantId,
            s.Member.CompanyId,
            s.Member.Id,
            s.Session.Session.PublicId,
            s.Session.Session.ContextVersion,
            warehouse.Version,
            business.Currency,
            business.MinorUnits,
            cart,
            customer,
            Lines = plan.Select(x => new { x.ItemVersion, x.UnitVersion, x.Unit.Factor, x.Commercial })
        }));
        return new(new(quoteId, business.Currency, business.MinorUnits, subtotal, subtotal - total, total,
            plan.Select(x => x.Commercial).ToArray()), plan, customer, reason);
    }

    public Task<SaleQuote> QuoteAsync(SessionData session, CheckoutCart input, CancellationToken ct) =>
        Pos(session, false, async s => (await PlanSale(s, await Ordinary(s, input.WarehouseId), input)).Quote, ct);

    private sealed record ConfirmedPayment(string Method, decimal Amount, decimal? Tender, decimal? Change);

    private static ConfirmedPayment CheckPayment(PaymentInput input, byte scale, bool refund = false)
    {
        if (input.Method is not ("CASH" or "CARD_MANUAL" or "BANK_MANUAL") || Money(input.Amount, scale) == 0)
            throw Invalid("Select a supported method and enter a positive amount.");
        if (input.Method == "CASH" && !refund)
        {
            if (input.Tender is not { } tender || Money(tender, scale) < input.Amount)
                throw Invalid("Cash tender must cover the applied amount.");
            return new(input.Method, input.Amount, tender, tender - input.Amount);
        }
        if (input.Tender.HasValue) throw Invalid("Cash tender applies only to incoming cash payments.");
        return new(input.Method, input.Amount, null, null);
    }

    private static Task<ulong> AppendPayment(Scope s, ulong sale, ulong? customerReturn, ConfirmedPayment payment,
        string? reason = null, Guid? operation = null, byte[]? hash = null) => s.Insert("""
        INSERT INTO payments(tenant_id,company_id,sale_id,return_id,actor_membership_id,method,direction,amount,cash_tender,
          cash_change,reason,posted_at,operation_key,request_hash)
        VALUES(@tenant,@company,@sale,@return,@actor,@method,@direction,@amount,@tender,@change,@reason,@now,@operation,@hash)
        """, ("sale", sale), ("return", customerReturn), ("method", payment.Method), ("direction", customerReturn is null ? "IN" : "REFUND"),
        ("amount", payment.Amount), ("tender", payment.Tender), ("change", payment.Change), ("reason", reason), ("now", s.Now),
        ("operation", operation), ("hash", hash));

    public Task<SaleDetail> CheckoutAsync(SessionData session, SaleInput input, string correlation, CancellationToken ct) =>
        Pos(session, false, async s =>
        {
            if (input.Cart is null || input.Payments is null || input.Payments.Count > 8 || input.Payments.Any(x => x is null))
                throw Invalid("Provide a cart and at most eight payments.");
            var warehouse = await Ordinary(s, input.Cart.WarehouseId);
            var hash = OperationHash(warehouse.Id, input);
            var replay = await OperationReplay(s, SaleCommand, input.OperationId, hash);
            if (replay is not null) return await ReadSale(s, replay.Id, original: true);
            var plan = await PlanSale(s, warehouse, input.Cart);
            var quote = plan.Quote;
            if (input.QuoteId != quote.QuoteId || input.ConfirmedTotal != quote.Total)
                throw new AppFailure(409, "REQUOTE_REQUIRED", "The checkout quote changed. Review and confirm the current total.");
            var payments = input.Payments.Select(x => CheckPayment(x, quote.MinorUnits)).ToArray();
            var paid = payments.Sum(x => x.Amount);
            if (paid > quote.Total || (paid < quote.Total && input.Cart.CustomerId is null))
                throw Invalid("Do not overpay. Outstanding sales require an active customer.");
            var document = await Document(s, warehouse, SaleCommand, null, quote.Total);
            await s.Execute("""
                INSERT INTO sales_invoices(tenant_id,company_id,document_id,warehouse_id,customer_id,customer_name,
                     business_name,business_phone,business_address,outlet_name,outlet_address,gross_total,discount_reason)
                SELECT @tenant,@company,@doc,@warehouse,@customer,@customerName,c.display_name,c.phone,LEFT(c.address,600),
                     b.name,LEFT(b.address,600),@gross,@reason
                FROM companies c JOIN branches b ON b.tenant_id=c.tenant_id AND b.company_id=c.id
                WHERE c.tenant_id=@tenant AND c.id=@company AND b.id=@outlet
                """, ("doc", document.Id), ("warehouse", warehouse.Id), ("customer", input.Cart.CustomerId),
                ("customerName", plan.CustomerName), ("outlet", warehouse.Branch), ("gross", quote.Subtotal), ("reason", plan.Reason));
            var number = 0;
            for (var i = 0; i < plan.Lines.Count; i++)
            {
                var line = plan.Lines[i];
                var left = line.Commercial.BaseQuantity;
                var grossLeft = line.Commercial.Gross;
                var discountLeft = line.Commercial.Discount;
                foreach (var allocation in line.Allocations)
                {
                    var gross = PosMath.Apportion(grossLeft, allocation.Quantity, left, quote.MinorUnits);
                    var discount = PosMath.Apportion(discountLeft, gross, grossLeft, quote.MinorUnits);
                    var lineId = await MakeLine(s, document.Id, warehouse.Id, ++number, line.Unit, allocation.Bucket.Lot,
                        "AVAILABLE", line.Commercial.Quantity, allocation.Quantity, allocation.Cost,
                        sale: new(i + 1, line.Commercial.Price, gross, gross - discount, line.OverrideReason));
                    await WriteMovement(s, document.Id, lineId, allocation.Bucket.Id, warehouse.Id, line.Unit.ItemId,
                        allocation.Bucket.Lot.Id, "AVAILABLE", -allocation.Quantity, -allocation.Cost);
                    left -= allocation.Quantity;
                    grossLeft -= gross;
                    discountLeft -= discount;
                }
            }
            foreach (var payment in payments) await AppendPayment(s, document.Id, null, payment);
            await LockInventoryCurrency(s);
            await CompleteOperation(s, document, SaleCommand, input.OperationId, hash, "POS checkout", correlation);
            return await ReadSale(s, document.Id, original: true);
        }, ct);

    public Task<SaleDetail> CheckoutResultAsync(SessionData session, Guid operationId, CancellationToken ct) =>
        Pos(session, false, async s =>
        {
            var id = await s.Scalar("""
                SELECT document_id FROM idempotency_keys
                WHERE tenant_id=@tenant AND company_id=@company AND actor_membership_id=@actor AND command='SALE' AND operation_key=@key
                """, ("key", operationId)) ?? throw Missing();
            return await ReadSale(s, Convert.ToUInt64(id), original: true);
        }, ct);
}
