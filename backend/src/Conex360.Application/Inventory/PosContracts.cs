using Conex360.Domain.Identity;

namespace Conex360.Application.Inventory;

public sealed record CheckoutDiscount(string Kind, decimal Value);
public sealed record CheckoutLine(ulong ItemId, ulong ItemUnitId, decimal Quantity, decimal? OverridePrice = null,
    CheckoutDiscount? Discount = null, string? OverrideReason = null);
public sealed record CheckoutCart(ulong WarehouseId, ulong? CustomerId, IReadOnlyList<CheckoutLine> Lines,
    CheckoutDiscount? Discount = null, string? DiscountReason = null);
public sealed record SaleQuoteLine(string Sku, string Name, string Unit, decimal Quantity, decimal BaseQuantity,
    decimal Price, decimal Gross, decimal Discount, decimal Net)
{
    public ulong? ItemId { get; init; }
}
public sealed record SaleQuote(string QuoteId, string Currency, byte MinorUnits, decimal Subtotal, decimal Discount,
    decimal Total, IReadOnlyList<SaleQuoteLine> Lines);
public sealed record PaymentInput(string Method, decimal Amount, decimal? Tender = null);
public sealed record SaleInput(Guid OperationId, CheckoutCart Cart, string QuoteId, decimal ConfirmedTotal,
    IReadOnlyList<PaymentInput> Payments);
public sealed record PaymentCommand(Guid OperationId, PaymentInput Payment, ulong? ReturnId = null, string? Reason = null);
public sealed record ReturnLineInput(ulong IssueId, decimal BaseQuantity, string? Condition = null);
public sealed record ReturnInput(Guid OperationId, string Reason, IReadOnlyList<ReturnLineInput> Lines, PaymentInput? Refund = null);
public sealed record SalePayment(ulong Id, string Method, string Direction, decimal Amount, decimal? Tender,
    decimal? Change, ulong? ReturnId, bool Initial, DateTime PostedAt);
public sealed record SaleReturn(ulong Id, string Number, decimal Credit);
public sealed record SaleSummary(ulong Id, string Number, DateOnly BusinessDate, string Warehouse, string Currency, decimal Total);
public sealed record SaleIssue(ulong Id, string Sku, string Lot, decimal BaseQuantity, decimal Remaining, decimal Net);
public sealed record SaleDetail(SaleSummary Sale, byte MinorUnits, string BusinessName, string? BusinessPhone,
    string? BusinessAddress, string OutletName, string? OutletAddress, string? CustomerName, decimal Subtotal, decimal Discount,
    decimal Paid, decimal Outstanding, IReadOnlyList<SaleQuoteLine> Lines, IReadOnlyList<SalePayment> Payments,
    IReadOnlyList<SaleReturn> Returns, IReadOnlyList<SaleIssue> Issues);
public sealed record PosCustomer(ulong Id, string Code, string Name, string? Phone, string? Email, string? Address,
    bool Active, bool SharedSupplier, ulong Version);
public sealed record CustomerInput(string Code, string Name, string? Phone, string? Email, string? Address,
    bool Active, ulong Version, ulong? SupplierId = null);

public interface IPosStore
{
    Task<SaleQuote> QuoteAsync(SessionData session, CheckoutCart input, CancellationToken ct);
    Task<SaleDetail> CheckoutAsync(SessionData session, SaleInput input, string correlation, CancellationToken ct);
    Task<SaleDetail> SaleAsync(SessionData session, ulong id, CancellationToken ct);
    Task<SaleDetail> CheckoutResultAsync(SessionData session, Guid operationId, CancellationToken ct);
    Task<IReadOnlyList<SaleSummary>> SalesAsync(SessionData session, string? search, ulong? before, CancellationToken ct);
    Task<SaleDetail> PayAsync(SessionData session, ulong id, PaymentCommand input, string correlation, CancellationToken ct);
    Task<SaleDetail> ReturnAsync(SessionData session, ulong id, ReturnInput input, string correlation, CancellationToken ct);
    Task<SaleDetail> ReprintAsync(SessionData session, ulong id, string correlation, CancellationToken ct);
    Task<IReadOnlyList<PosCustomer>> CustomersAsync(SessionData session, string? search, bool includeInactive, CancellationToken ct);
    Task<PosCustomer> SaveCustomerAsync(SessionData session, ulong? id, CustomerInput input, string correlation, CancellationToken ct);
    Task<IReadOnlyList<StockOperationDifference>> ReconcilePosAsync(SessionData session, CancellationToken ct);
}
