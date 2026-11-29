using Conex360.Application.Inventory;

namespace Conex360.Api.Identity;

public static class PosEndpoints
{
    public static void MapPos(this WebApplication app, bool enabled)
    {
        var g = app.MapGroup("/api/v1/pos").RequireAuthorization("Business")
            .AddEndpointFilter<CsrfFilter>().AddEndpointFilter<BusinessContextFilter>();
        g.MapPost("/quote", (CheckoutCart input, HttpContext h, IPosStore store, CancellationToken ct) =>
            store.QuoteAsync(IdentitySetup.Session(h), input, ct));
        g.MapPost("/sales", (SaleInput input, HttpContext h, IPosStore store, CancellationToken ct) =>
            store.CheckoutAsync(IdentitySetup.Session(h), input, h.TraceIdentifier, ct));
        g.MapGet("/sales", (string? search, ulong? before, HttpContext h, IPosStore store, CancellationToken ct) =>
            store.SalesAsync(IdentitySetup.Session(h), search, before, ct));
        g.MapGet("/sales/{id}", (ulong id, HttpContext h, IPosStore store, CancellationToken ct) =>
            store.SaleAsync(IdentitySetup.Session(h), id, ct));
        g.MapGet("/checkout-results/{operationId:guid}", (Guid operationId, HttpContext h, IPosStore store, CancellationToken ct) =>
            store.CheckoutResultAsync(IdentitySetup.Session(h), operationId, ct));
        g.MapPost("/sales/{id}/payments", (ulong id, PaymentCommand input, HttpContext h, IPosStore store, CancellationToken ct) =>
            store.PayAsync(IdentitySetup.Session(h), id, input, h.TraceIdentifier, ct));
        g.MapPost("/sales/{id}/returns", (ulong id, ReturnInput input, HttpContext h, IPosStore store, CancellationToken ct) =>
            store.ReturnAsync(IdentitySetup.Session(h), id, input, h.TraceIdentifier, ct)).RequireAuthorization("Administrator");
        g.MapPost("/sales/{id}/reprint", (ulong id, HttpContext h, IPosStore store, CancellationToken ct) =>
            store.ReprintAsync(IdentitySetup.Session(h), id, h.TraceIdentifier, ct));
        g.MapGet("/customers", (string? search, bool? includeInactive, HttpContext h, IPosStore store, CancellationToken ct) =>
            store.CustomersAsync(IdentitySetup.Session(h), search, includeInactive == true, ct));
        g.MapPost("/customers", (CustomerInput input, HttpContext h, IPosStore store, CancellationToken ct) =>
            store.SaveCustomerAsync(IdentitySetup.Session(h), null, input, h.TraceIdentifier, ct));
        g.MapPut("/customers/{id}", (ulong id, CustomerInput input, HttpContext h, IPosStore store, CancellationToken ct) =>
            store.SaveCustomerAsync(IdentitySetup.Session(h), id, input, h.TraceIdentifier, ct));
        g.MapGet("/reconcile", (HttpContext h, IPosStore store, CancellationToken ct) =>
            store.ReconcilePosAsync(IdentitySetup.Session(h), ct)).RequireAuthorization("Administrator");
        if (!enabled) g.ExcludeFromDescription();
    }
}
