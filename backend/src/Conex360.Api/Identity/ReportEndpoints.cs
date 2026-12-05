using System.Text;
using System.Text.RegularExpressions;
using Conex360.Application.Inventory;

namespace Conex360.Api.Identity;

public static partial class ReportEndpoints
{
    private static readonly HashSet<string> Keys = new(StringComparer.Ordinal)
    {
        "dashboard", "sales", "inventory", "stock-operations", "purchasing", "manufacturing",
        "payments", "margins", "audit", "reconciliation"
    };

    public static void MapReports(this WebApplication app)
    {
        var reports = app.MapGroup("/api/v1/reports").RequireAuthorization("Business")
            .AddEndpointFilter<BusinessContextFilter>();
        if (!app.Services.GetRequiredService<InventorySettings>().PosEnabled) reports.ExcludeFromDescription();
        reports.MapGet("/{key}", async (string key, [AsParameters] ReportFilter filter, HttpContext h,
            IReportStore store, CancellationToken ct) =>
            !Keys.Contains(key) ? Results.NotFound() :
            Results.Ok(await store.ReportAsync(IdentitySetup.Session(h), key, filter, false, ct)));
        reports.MapGet("/{key}/csv", async (string key, [AsParameters] ReportFilter filter, HttpContext h,
            IReportStore store, CancellationToken ct) =>
        {
            if (!Keys.Contains(key) || key is "dashboard" or "reconciliation") return Results.NotFound();
            var data = await store.ReportAsync(IdentitySetup.Session(h), key, filter, true, ct);
            var table = data.Tables.Values.Single();
            var csv = new StringBuilder("\uFEFF");
            csv.AppendLine(string.Join(',', table.Columns.Select(Cell)));
            foreach (var row in table.Rows)
            {
                ct.ThrowIfCancellationRequested();
                csv.AppendLine(string.Join(',', row.Select(Cell)));
            }
            return Results.File(Encoding.UTF8.GetBytes(csv.ToString()), "text/csv; charset=utf-8", $"conex360-{key}.csv");
        });
    }

    private static string Cell(string? input)
    {
        var value = input ?? "";
        var trimmed = value.TrimStart();
        if (value.StartsWith('\t') || value.StartsWith('\r') || value.StartsWith('\n') ||
            (trimmed.Length > 0 && "=+-@".Contains(trimmed[0]) && !SafeNumber().IsMatch(value)) ||
            (value.Length > 1 && value[0] == '0' && value.All(char.IsAsciiDigit)))
            value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    [GeneratedRegex(@"^-?[0-9]+(?:\.[0-9]+)?\z")]
    private static partial Regex SafeNumber();
}
