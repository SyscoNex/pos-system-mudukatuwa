using System.Text.Json;
using Conex360.Application.Catalog;
using Conex360.Application.Identity;
using Conex360.Application.Inventory;
using Conex360.Application.Organization;
using Conex360.Domain.Identity;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;

namespace Conex360.IntegrationTests;

public sealed class PosMySqlFactAttribute : FactAttribute
{
    public PosMySqlFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("CONEX360_MYSQL_APPROVED") != "1" ||
            Environment.GetEnvironmentVariable("CONEX360_POS_MYSQL_APPROVED") != "1")
            Skip = "Requires separately approved P1-08 schema and synthetic MySQL target.";
    }
}

public sealed partial class MySqlIdentityTests
{
    [PosMySqlFact]
    public async Task CheckoutPaymentsReturnsAndStockRemainAtomic()
    {
        var services = f.App.Services;
        var settings = services.GetRequiredService<InventorySettings>();
        var catalogSettings = services.GetRequiredService<CatalogSettings>();
        var orgSettings = services.GetRequiredService<OrganizationSettings>();
        var previous = (settings.Enabled, settings.StockOperationsEnabled, settings.PosEnabled, catalogSettings.Enabled, orgSettings.Enabled);
        settings.Enabled = settings.StockOperationsEnabled = settings.PosEnabled = catalogSettings.Enabled = orgSettings.Enabled = true;

        try
        {
            var pos = services.GetRequiredService<IPosStore>();
            var inv = services.GetRequiredService<IInventoryStore>();
            var ops = services.GetRequiredService<IStockOperations>();
            var cat = services.GetRequiredService<ICatalogStore>();
            var org = services.GetRequiredService<IOrganizationStore>();
            var owner = (await f.Login()).Data;
            var another = (await f.Login(f.Shared.MembershipId)).Data;
            var grant = await org.SaveOutletAsync(owner, null, new("P108-POS", "Synthetic POS Outlet", null, null, null, true, 0, "=1+1"), "test", default);
            var other = await org.SaveOutletAsync(owner, null, new("P108-OTHER", "Synthetic Other Outlet", null, null, null, true, 0, "Fixture"), "test", default);
            var warehouse = Assert.Single(await org.WarehousesAsync(owner, grant.Id, default));
            var outside = Assert.Single(await org.WarehousesAsync(owner, other.Id, default));
            await cat.InitializeUnitsAsync(owner, "test", default);
            var unit = (await cat.UnitsAsync(owner, default)).Single(x => x.Code == "EA").Id;
            var item = await cat.SaveProductAsync(owner, null, new("P108-OIL", "Synthetic checkout oil", null, null, unit,
                "FINISHED", true, true, false, "LOT", true, true, 0, "Fixture",
                [new(null, unit, 1, null, 100.005m, true, true, true, 0, [new(null, "000108001", true, 0)])]), "test", default);
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow,
                TimeZoneInfo.FindSystemTimeZoneById("Asia/Colombo")).DateTime);
            ReceiptLine Seed(decimal qty, decimal cost, string lot, int expires, string condition = "AVAILABLE") =>
                new(item.Product.Id, item.Units[0].Id, item.Product.Version, item.Units[0].Version, qty, cost, false,
                    condition, lot, null, today.AddDays(-2), today.AddDays(expires));
            await inv.PostAsync(owner, true, new(Guid.NewGuid(), warehouse.Id, warehouse.Version, "LKR", today,
                null, null, null, [Seed(5, 2.123456m, "P108-EARLY", 0), Seed(30, 3m, "P108-LATE", 8),
                Seed(6, 1m, "P108-EXPIRED", -1, "HOLD")]), "test", default);

            var customer = await pos.SaveCustomerAsync(owner, null, new("P108-CUST", "Synthetic Customer", null, null, null, true, 0), "test", default);
            var staffInvite = await org.CreateStaffAsync(owner, new(Guid.NewGuid().ToString("N") + "@example.invalid",
                "Synthetic Cashier", [grant.Id], "Fixture"), "test", default);
            var login = await f.Service.LoginAsync(staffInvite.Email, staffInvite.TemporaryPassword, "test", default);
            var staff = (await f.Service.ChangePasswordAsync(login.Data, staffInvite.TemporaryPassword, SessionSecrets.Create(), "test", default)).Data;
            CheckoutCart Cart(decimal quantity) => new(warehouse.Id, customer.Id, [new(item.Product.Id, item.Units[0].Id, quantity)]);
            Task<SaleDetail> Post(SaleInput input) => pos.CheckoutAsync(owner, input, "test", default);
            Task<IReadOnlyList<StockRow>> Stock() => inv.StockAsync(owner,
                new(warehouse.Id, item.Product.Id, null, null, null, null), default);

            var cart = Cart(6) with { Discount = new("FIXED", 0.03m), DiscountReason = "Synthetic discount" };
            var quote = await pos.QuoteAsync(owner, cart, default);
            Assert.Equal(600.03m, quote.Subtotal);
            Assert.Equal(600m, quote.Total);
            await Assert.ThrowsAsync<AppFailure>(() => pos.QuoteAsync(staff, cart, default));
            await Assert.ThrowsAsync<AppFailure>(() => pos.QuoteAsync(staff, Cart(1) with { WarehouseId = outside.Id }, default));
            await Assert.ThrowsAsync<AppFailure>(() => pos.QuoteAsync(another, cart, default));
            await Assert.ThrowsAsync<AppFailure>(() => pos.QuoteAsync(owner, Cart(36), default));
            var request = new SaleInput(Guid.NewGuid(), cart, quote.QuoteId, quote.Total,
                [new("CASH", 100m, 120m), new("CARD_MANUAL", 300m)]);
            await Assert.ThrowsAsync<AppFailure>(() => Post(request with { ConfirmedTotal = 599m }));
            Assert.Equal(35m, (await Stock()).Sum(x => x.Available));
            var first = await Task.WhenAll(Post(request), Post(request));
            Assert.Equal(first[0].Sale.Id, first[1].Sale.Id);
            var id = first[0].Sale.Id;
            Assert.Equal(20m, first[0].Payments.First().Change);
            Assert.Equal(200m, first[0].Outstanding);
            Assert.Equal(29m, (await Stock()).Sum(x => x.Available));
            await Assert.ThrowsAsync<AppFailure>(() => Post(request with { Payments = [] }));
            Assert.Equal(id, (await pos.CheckoutResultAsync(owner, request.OperationId, default)).Sale.Id);
            Assert.Empty((await pos.SaleAsync(staff, id, default)).Issues);
            Assert.DoesNotContain("carriedValue", JsonSerializer.Serialize(await pos.SaleAsync(staff, id, default)), StringComparison.OrdinalIgnoreCase);
            await Assert.ThrowsAsync<AppFailure>(() => pos.SaleAsync(another, id, default));

            var lastPayment = new PaymentCommand(Guid.NewGuid(), new("BANK_MANUAL", 200m));
            Assert.Equal(0m, (await pos.PayAsync(staff, id, lastPayment, "test", default)).Outstanding);
            Assert.Equal(3, (await pos.PayAsync(staff, id, lastPayment, "test", default)).Payments.Count);
            var original = await pos.ReprintAsync(staff, id, "test", default);
            Assert.Equal(200m, original.Outstanding);
            Assert.Equal(2, original.Payments.Count);

            var sale = await pos.SaleAsync(owner, id, default);
            var early = sale.Issues.Single(x => x.Lot == "P108-EARLY");
            var returnInput = new ReturnInput(Guid.NewGuid(), "Synthetic return", [new(early.Id, 2)], new("CASH", 999m));
            await Assert.ThrowsAsync<AppFailure>(() => pos.ReturnAsync(owner, id, returnInput, "test", default));
            Assert.Empty((await pos.SaleAsync(owner, id, default)).Returns);
            Assert.DoesNotContain(await Stock(), x => x.Lot == "P108-EARLY" && x.Condition == "HOLD");
            var partial = await pos.ReturnAsync(owner, id, returnInput with { Refund = null }, "test", default);
            var held = Assert.Single((await Stock()), x => x.Lot == "P108-EARLY" && x.Condition == "HOLD");
            Assert.Equal(2m, held.OnHand);
            Assert.Equal(4.246912m, held.OperationalValue);
            var credit = Assert.Single(partial.Returns);
            var refund = new PaymentCommand(Guid.NewGuid(), new("CASH", credit.Credit), credit.Id, "Synthetic refund");
            await Assert.ThrowsAsync<AppFailure>(() => pos.PayAsync(staff, id, refund, "test", default));
            async Task<bool> TryRefund(PaymentCommand p)
            {
                try { await pos.PayAsync(owner, id, p, "test", default); return true; }
                catch (AppFailure) { return false; }
            }
            Assert.Single(await Task.WhenAll(TryRefund(refund), TryRefund(refund with { OperationId = Guid.NewGuid() })), x => x);
            var finalReturn = await pos.ReturnAsync(owner, id, new(Guid.NewGuid(), "Damaged return",
                [new(early.Id, 3, "DAMAGED")]), "test", default);
            Assert.Equal(early.Net, finalReturn.Returns.Sum(x => x.Credit));
            Assert.Equal(6.370368m, Assert.Single(await Stock(), x => x.Condition == "DAMAGED").OperationalValue);

            var transfer = await ops.RequestAsync(owner, new(Guid.NewGuid(), warehouse.Id, outside.Id, null, null,
                [new(item.Product.Id, item.Units[0].Id, item.Product.Version, item.Units[0].Version, 2)]), "test", default);
            await ops.TransferStepAsync(owner, transfer.Id, "confirm", new(Guid.NewGuid(), null), "test", default);
            await Assert.ThrowsAsync<AppFailure>(() => pos.QuoteAsync(owner, Cart(28), default));
            var last = Cart(27);
            var lastQuote = await pos.QuoteAsync(owner, last, default);
            var lastOrder = new SaleInput(Guid.NewGuid(), last, lastQuote.QuoteId, lastQuote.Total, []);
            var count = await ops.StartCountAsync(owner, new(Guid.NewGuid(), warehouse.Id), "test", default);
            await Assert.ThrowsAsync<AppFailure>(() => Post(lastOrder));
            var countView = await ops.CountAsync(owner, count.Id, default);
            await ops.FinishCountAsync(owner, count.Id, true, new(Guid.NewGuid(), countView.Count.Version, "Synthetic cancellation", "LKR", null), "test", default);
            async Task<bool> TrySale(SaleInput p)
            {
                try { await Post(p); return true; }
                catch (AppFailure) { return false; }
            }
            Assert.Single(await Task.WhenAll(TrySale(lastOrder), TrySale(lastOrder with { OperationId = Guid.NewGuid() })), x => x);
            Assert.Equal(0m, (await Stock()).Sum(x => x.Available));
            Assert.Empty(await pos.ReconcilePosAsync(owner, default));
            await Assert.ThrowsAsync<MySqlException>(() => f.Sql("UPDATE payments SET amount=amount WHERE sale_id=@sale", ("sale", id)));
            await Assert.ThrowsAsync<MySqlException>(() => f.Sql("DELETE FROM sales_invoices WHERE document_id=@sale", ("sale", id)));

            // Leave a small active lot for the opt-in Playwright checkout.
            var supplier = await cat.SaveSupplierAsync(owner, null,
                new("P108-SUP", "Synthetic supplier", null, null, null, null, null, true, 0, "Fixture"), "test", default);
            await inv.PostAsync(owner, false, new(Guid.NewGuid(), warehouse.Id, warehouse.Version, "LKR", today,
                supplier.Id, null, null, [Seed(10, 3m, "P108-BROWSER", 9)]), "test", default);
            if (Environment.GetEnvironmentVariable("CONEX360_REPORTS_MYSQL") == "1")
            {
                var reserved = Assert.Single((await ops.TransferAsync(owner, transfer.Id, default)).Reservations);
                await ops.AllocationAsync(owner, transfer.Id, "dispatch",
                    new(Guid.NewGuid(), [new(reserved.Id, 1, null)], null), "test", default);
                var reports = services.GetRequiredService<IReportStore>();
                var filter = new ReportFilter(today, today, grant.Id, null, null, null, null, null, 30, null, null, null, null, null, null);
                Task<BusinessReport> Run(SessionData session, string key) => reports.ReportAsync(session, key, filter, false, default);
                var dashboard = await Run(owner, "dashboard");
                var row = Assert.Single(dashboard.Tables["Period sales"].Rows);
                Assert.Equal("2", row[6]);
                Assert.Equal("0.03", row[2]);
                decimal Exact(string? value) => decimal.Parse(value!, System.Globalization.CultureInfo.InvariantCulture);
                Assert.Equal(600m + lastQuote.Total - early.Net, Exact(row[5]));
                var margin = Assert.Single((await Run(owner, "margins")).Tables["Operational merchandise margin"].Rows);
                Assert.Equal(84m, Exact(margin[2]));
                Assert.Equal(Exact(row[5]) - 84m, Exact(margin[3]));
                var cash = (await Run(owner, "payments")).Tables["Payments and refunds during period"].Rows.Single(x => x[0] == "CASH");
                Assert.Equal(100m, Exact(cash[2]));
                Assert.Equal(credit.Credit, Exact(cash[3]));
                var yesterday = today.AddDays(-1);
                var earlier = await reports.ReportAsync(owner, "payments", filter with { From = yesterday, To = yesterday }, false, default);
                Assert.Empty(earlier.Tables["Payments and refunds during period"].Rows);
                using var client = await f.Client();
                using var csv = await client.GetAsync("/api/v1/reports/audit/csv?section=Business%20activity");
                Assert.Equal(System.Net.HttpStatusCode.OK, csv.StatusCode);
                Assert.Contains("\"'=1+1\"", await csv.Content.ReadAsStringAsync());
                var balances = Assert.Single(dashboard.Tables["Current amounts owed and credit"].Rows);
                Assert.Equal(lastQuote.Total, Exact(balances[1]));
                Assert.Equal(early.Net - credit.Credit, Exact(balances[2]));
                var transit = dashboard.Tables["Pending transfers"];
                Assert.Equal("1", Assert.Single(transit.Rows)[Array.IndexOf(transit.Columns, "In transit")]);
                Assert.NotEmpty(dashboard.Tables["Current expiry alerts"].Rows);
                Assert.Empty((await Run(another, "sales")).Tables["Period sales"].Rows);
                var staffInventory = (await Run(staff, "inventory")).Tables["Current inventory"];
                Assert.DoesNotContain("Operational carried value", staffInventory.Columns);
                await Assert.ThrowsAsync<AppFailure>(() => Run(staff, "margins"));
                foreach (var key in new[] { "sales", "payments", "purchasing", "manufacturing", "stock-operations", "margins", "audit" })
                    Assert.NotEmpty((await Run(owner, key)).Tables);
                var export = await reports.ReportAsync(staff, "inventory", filter with { Section = "Current inventory" }, true, default);
                Assert.Equal(staffInventory.Rows.Count, Assert.Single(export.Tables).Value.Rows.Count);
                await Assert.ThrowsAsync<AppFailure>(() => reports.ReportAsync(owner, "sales", filter with { From = today.AddDays(-366) }, false, default));
            }
        }
        finally
        {
            (settings.Enabled, settings.StockOperationsEnabled, settings.PosEnabled, catalogSettings.Enabled, orgSettings.Enabled) = previous;
        }
    }
}
