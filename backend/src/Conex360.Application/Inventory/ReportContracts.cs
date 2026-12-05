using Conex360.Domain.Identity;

namespace Conex360.Application.Inventory;

public sealed record ReportFilter(DateOnly? From, DateOnly? To, ulong? Outlet, ulong? Warehouse, ulong? Product,
    ulong? Category, ulong? Party, string? Search, int? Horizon, string? Group, ulong? Actor, string? Action,
    string? Entity, int? Page, string? Section);
public sealed record ReportTable(string[] Columns, IReadOnlyList<string?[]> Rows, bool More)
{
    public IReadOnlyList<string?>? ProductIds { get; init; }
}
public sealed record BusinessReport(DateOnly From, DateOnly To, DateOnly Today, string Currency, string Timezone,
    DateTimeOffset GeneratedAt, IReadOnlyDictionary<string, ReportTable> Tables);

public interface IReportStore
{
    Task<BusinessReport> ReportAsync(SessionData session, string key, ReportFilter filter, bool export, CancellationToken ct);
}
