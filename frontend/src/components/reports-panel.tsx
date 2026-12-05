"use client";

import { ProductImage } from "./product-image";

import Link from "next/link";
import { useEffect, useState, type FormEvent } from "react";
import { api, type Business, type Session } from "@/lib/api/identity";
import { reportNames } from "@/lib/report-names";

type Table = {
  columns: string[];
  rows: (string | null)[][];
  more: boolean;
  productIds?: (string | null)[] | null;
};
type Report = {
  from: string;
  to: string;
  today: string;
  currency: string;
  timezone: string;
  generatedAt: string;
  tables: Record<string, Table>;
};
type Outlet = { id: string; name: string };
type Filters = Record<string, string>;
const restricted = new Set(["margins", "audit", "reconciliation"]);
const drillDown: Record<string, string> = {
  "Today’s net sales": "sales",
  "Period sales": "sales",
  "Product sales": "sales",
  "Outlet sales": "sales",
  "Sales trend": "sales",
  "Payments and refunds during period": "payments",
  "Current amounts owed and credit": "payments",
  "Currently out of stock": "inventory",
  "Current expiry alerts": "inventory",
  "Pending transfers": "stock-operations",
  "Recent production": "manufacturing",
  "Business activity": "audit",
};

function companyDate(zone: string) {
  const parts = new Intl.DateTimeFormat("en", {
    timeZone: zone,
    year: "numeric",
    month: "2-digit",
    day: "2-digit",
  }).formatToParts(new Date());
  return ["year", "month", "day"]
    .map((name) => parts.find((p) => p.type === name)?.value)
    .join("-");
}

function shiftDay(date: string, days: number) {
  const stamp = new Date(date + "T00:00:00Z");
  stamp.setUTCDate(stamp.getUTCDate() + days);
  return stamp.toISOString().slice(0, 10);
}

function presetDates(value: string, today: string): Filters {
  switch (value) {
    case "today":
      return { from: today, to: today };
    case "yesterday":
      return { from: shiftDay(today, -1), to: shiftDay(today, -1) };
    case "month":
      return { from: today.slice(0, 8) + "01", to: today };
    case "30":
      return { from: shiftDay(today, -29), to: today };
    default:
      return { from: shiftDay(today, -6), to: today };
  }
}

function scaled(value: string | null | undefined) {
  if (!value || !/^-?\d+(?:\.\d+)?$/.test(value)) return 0n;
  const negative = value.startsWith("-");
  const [whole = "0", fraction = ""] = value.replace("-", "").split(".");
  const amount =
    BigInt(whole) * 1_000_000n + BigInt(fraction.padEnd(6, "0").slice(0, 6));
  return negative ? -amount : amount;
}

const palette = ["#087b66", "#4664d5", "#bd641c", "#9b4795"];
const magnitude = (n: bigint) => (n < 0n ? -n : n);
const ratio = (n: bigint, max: bigint) =>
  Number((n * 10_000n) / (max || 1n)) / 100;
const methodLabel: Record<string, string> = {
  CASH: "Cash",
  CARD_MANUAL: "Manual card",
  BANK_MANUAL: "Manual bank",
};

function Chart({ table, title }: { table: Table; title: string }) {
  const currencyIndex = table.columns.indexOf("Currency");
  if (
    !table.rows.length ||
    new Set(table.rows.map((row) => row[currencyIndex])).size !== 1
  )
    return null;
  const currency = table.rows[0]?.[currencyIndex];
  const payments = title === "Payments and refunds during period";
  const index = table.columns.indexOf(payments ? "Incoming" : "Net sales");
  if (index < 0) return null;
  const trend = title === "Sales trend";
  const points = table.rows.map((row) => ({
    name:
      methodLabel[row[0] ?? ""] ??
      (title === "Product sales" ? row[1] : row[0]),
    exact: row[index],
    n: scaled(row[index]),
  }));
  if (payments) {
    const incoming = points.filter((point) => point.n > 0n);
    const total = incoming.reduce((sum, point) => sum + point.n, 0n);
    if (!total)
      return (
        <p className="report-chart-caption">
          No incoming payments during this period.
        </p>
      );
    const slices = incoming.map((point, i) => {
      const prior = incoming
        .slice(0, i)
        .reduce((sum, item) => sum + item.n, 0n);
      const from = ratio(prior, total);
      return (
        palette[i % palette.length] +
        " " +
        from +
        "% " +
        ratio(prior + point.n, total) +
        "%"
      );
    });
    return (
      <figure className="report-donut-chart">
        <div
          className="report-donut"
          aria-hidden="true"
          style={{ background: "conic-gradient(" + slices.join(",") + ")" }}
        >
          <span>
            Incoming
            <br />
            <strong>{currency}</strong>
          </span>
        </div>
        <figcaption>
          <strong>Incoming payments by method</strong>
          <ul>
            {incoming.map((point, i) => (
              <li key={point.name}>
                <i style={{ background: palette[i % palette.length] }} />
                <span>{point.name}</span>
                <b>{point.exact}</b>
              </li>
            ))}
          </ul>
        </figcaption>
      </figure>
    );
  }
  if (trend) {
    const min = points.reduce((low, p) => (p.n < low ? p.n : low), 0n);
    const max = points.reduce((high, p) => (p.n > high ? p.n : high), 0n);
    const y = (n: bigint) =>
      max === min ? 100 : 100 - ratio(n - min, max - min);
    const x = (i: number) =>
      points.length === 1 ? 50 : (100 * i) / (points.length - 1);
    const coords = points.map((p, i) => x(i) + "," + y(p.n)).join(" ");
    return (
      <figure className="report-trend">
        <figcaption>Net sales trend · {currency}</figcaption>
        <svg
          viewBox="-2 -6 104 112"
          preserveAspectRatio="none"
          role="img"
          aria-label="Net sales trend. Exact values in the table below."
        >
          <line
            x1="0"
            x2="100"
            y1={y(0n)}
            y2={y(0n)}
            className="report-trend-baseline"
            vectorEffect="non-scaling-stroke"
          />
          <polyline
            points={coords}
            className="report-trend-line"
            vectorEffect="non-scaling-stroke"
          />
          {points.map((p, i) => (
            <line
              key={i}
              x1={x(i)}
              x2={x(i)}
              y1={y(p.n)}
              y2={y(p.n)}
              className="report-trend-point"
              vectorEffect="non-scaling-stroke"
            >
              <title>
                {p.name} · {currency} {p.exact}
              </title>
            </line>
          ))}
        </svg>
        <div className="report-trend-labels">
          <span>{points[0]?.name}</span>
          {points.length > 1 && <span>{points.at(-1)?.name}</span>}
        </div>
      </figure>
    );
  }
  const max = points.reduce(
    (largest, p) => (magnitude(p.n) > largest ? magnitude(p.n) : largest),
    0n,
  );
  return (
    <figure className="report-ranked">
      <figcaption>Net sales · {currency}</figcaption>
      {points.map((p, i) => (
        <div key={i} className="report-ranked-row">
          <div>
            <span>{p.name}</span>
            <strong>{p.exact}</strong>
          </div>
          <div className="report-ranked-track" aria-hidden="true">
            <i
              className={p.n < 0n ? "negative" : ""}
              style={{ width: ratio(magnitude(p.n), max) + "%" }}
            />
          </div>
        </div>
      ))}
    </figure>
  );
}

function ExpiryChart({ table }: { table: Table }) {
  const index = table.columns.indexOf("Expired");
  if (index < 0 || !table.rows.length) return null;
  const expired = table.rows.filter((row) => row[index] === "Yes").length;
  const upcoming = table.rows.length - expired;
  return (
    <figure className="report-ranked">
      <figcaption>
        {table.more
          ? "Stock rows in this preview"
          : "Stock rows with expiry alerts"}
      </figcaption>
      <div className="report-expiry-track" aria-hidden="true">
        <i style={{ flex: expired }} />
        <i style={{ flex: upcoming }} />
      </div>
      <div className="report-trend-labels">
        <span>{expired} expired</span>
        <span>{upcoming} expiring soon</span>
      </div>
    </figure>
  );
}

const dashboardOrder = [
  "Sales trend",
  "Payments and refunds during period",
  "Outlet sales",
  "Product sales",
  "Current expiry alerts",
];
function dashboardSections(tables: Record<string, Table>, dashboard: boolean) {
  if (!dashboard) return Object.entries(tables);
  return Object.entries(tables).sort(([a], [b]) => {
    const rank = (name: string) => {
      const index = dashboardOrder.indexOf(name);
      return index < 0 ? dashboardOrder.length : index;
    };
    return rank(a) - rank(b);
  });
}

function DashboardKpis({ tables }: { tables: Record<string, Table> }) {
  const definitions = [
    ["Today’s net sales", "Net sales", "Net sales today", "Today"],
    ["Period sales", "Net sales", "Net sales", "Selected period"],
    ["Period sales", "Completed sales", "Completed sales", "Selected period"],
    [
      "Current amounts owed and credit",
      "Owed",
      "Customer balances owed",
      "Current",
    ],
  ];
  return (
    <dl className="report-kpis">
      {definitions.map(([section, column, label, scope]) => {
        const table = tables[section!];
        const index = table?.columns.indexOf(column!) ?? -1;
        const currency = table?.columns.indexOf("Currency") ?? -1;
        return (
          <div key={label}>
            <dt>{label}</dt>
            <dd>
              {table?.rows.length && index >= 0
                ? table.rows.map((row, i) => (
                    <span key={i}>
                      {column !== "Completed sales" && currency >= 0
                        ? row[currency] + " "
                        : ""}
                      {row[index]}
                    </span>
                  ))
                : "—"}
            </dd>
            <small>{scope}</small>
          </div>
        );
      })}
    </dl>
  );
}

function sectionQuery(filter: Filters, page = 1) {
  const q = new URLSearchParams(
    Object.entries(filter).filter(([, value]) => value !== ""),
  );
  q.set("page", String(page));
  return q;
}

export function ReportsPanel({
  session,
  business,
  reportKey,
}: {
  session: Session;
  business: Business;
  reportKey?: string;
}) {
  const admin = session.memberships.some(
    (m) => m.id === session.selectedMembershipId && m.role === "ADMINISTRATOR",
  );
  const context = session.contextVersion;
  const key = reportKey ?? "";
  const dashboard = key === "dashboard";
  const today = companyDate(business.timezone);
  const [preset, setPreset] = useState("7");
  const [draft, setDraft] = useState<Filters>(() => presetDates("7", today));
  const [filter, setFilter] = useState(draft);
  const [page, setPage] = useState(1);
  const [outlets, setOutlets] = useState<Outlet[]>([]);
  const [warehouses, setWarehouses] = useState<
    { id: string; name: string; branchId: string }[]
  >([]);
  const [data, setData] = useState<Report>();
  const [error, setError] = useState("");
  const [exportError, setExportError] = useState("");
  const [exporting, setExporting] = useState("");
  useEffect(() => {
    if (!key || (restricted.has(key) && !admin)) return;
    const abort = new AbortController();
    void api<{ outlets: Outlet[]; selectedBranchId: string | null }>(
      "/organization/context",
      { signal: abort.signal },
      context,
    )
      .then((scope) =>
        setOutlets(
          scope.outlets.filter(
            (outlet) =>
              !scope.selectedBranchId || outlet.id === scope.selectedBranchId,
          ),
        ),
      )
      .catch(() => {});
    if (!dashboard && key !== "audit" && key !== "reconciliation")
      void api<typeof warehouses>(
        "/inventory/warehouses",
        { signal: abort.signal },
        context,
      )
        .then(setWarehouses)
        .catch(() => {});
    return () => abort.abort();
  }, [context, key, admin, dashboard]);

  useEffect(() => {
    if (!key || (restricted.has(key) && !admin)) return;
    const abort = new AbortController();
    void api<Report>(
      "/reports/" + key + "?" + sectionQuery(filter, page),
      { signal: abort.signal },
      context,
    )
      .then(setData)
      .catch((e: unknown) => {
        if (!abort.signal.aborted)
          setError(e instanceof Error ? e.message : "Could not load report.");
      });
    return () => abort.abort();
  }, [context, key, filter, page, admin]);

  function apply(event: FormEvent) {
    event.preventDefault();
    setData(undefined);
    setError("");
    setExportError("");
    setPage(1);
    setFilter({ ...draft });
  }

  async function download(section: string) {
    setExporting(section);
    setExportError("");
    try {
      const query = sectionQuery({ ...filter, section });
      const response = await fetch("/api/v1/reports/" + key + "/csv?" + query, {
        cache: "no-store",
        credentials: "same-origin",
        headers: { "X-Conex360-Context": context },
      });
      if (!response.ok) {
        const problem = (await response.json().catch(() => null)) as {
          title?: string;
        } | null;
        throw new Error(problem?.title ?? "Could not export report.");
      }
      const url = URL.createObjectURL(await response.blob());
      const link = document.createElement("a");
      link.href = url;
      link.download = "conex360-" + key + ".csv";
      link.click();
      setTimeout(() => URL.revokeObjectURL(url), 1_000);
    } catch (e) {
      setExportError(
        e instanceof Error ? e.message : "Could not export report.",
      );
    } finally {
      setExporting("");
    }
  }

  function change(name: string, value: string) {
    setDraft((old) => ({
      ...old,
      [name]: value,
      ...(name === "outlet" ? { warehouse: "" } : {}),
    }));
  }

  if (!key)
    return (
      <section className="report-page">
        <h1>Reports</h1>
        <div className="private-cards">
          {Object.entries(reportNames)
            .filter(([route]) => admin || !restricted.has(route))
            .map(([route, name]) => (
              <section key={route}>
                <h2>
                  <Link href={"/reports/" + route}>{name}</Link>
                </h2>
              </section>
            ))}
        </div>
      </section>
    );
  if (restricted.has(key) && !admin)
    return <p role="alert">This report requires an Administrator.</p>;
  const outletLabel =
    outlets.find((x) => x.id === filter.outlet)?.name ??
    "All outlets in workspace scope";

  return (
    <section className="report-page">
      <header className="private-page-heading">
        <h1>{dashboard ? "Dashboard" : reportNames[key]}</h1>
        <p>
          {business.displayName} · {business.timezone}
        </p>
        <Link href="/reports">All reports</Link>
      </header>
      {key !== "reconciliation" && (
        <form className="settings-card report-filters" onSubmit={apply}>
          <label>
            Period
            <select
              value={preset}
              onChange={(e) => {
                setPreset(e.target.value);
                if (e.target.value !== "custom")
                  setDraft((old) => ({
                    ...old,
                    ...presetDates(e.target.value, today),
                  }));
              }}
            >
              <option value="today">Today</option>
              <option value="yesterday">Yesterday</option>
              <option value="7">Last 7 days</option>
              <option value="30">Last 30 days</option>
              <option value="month">This month</option>
              <option value="custom">Custom range</option>
            </select>
          </label>
          {["from", "to"].map((name) => (
            <label key={name}>
              {name === "from" ? "From" : "Through"}
              <input
                type="date"
                required
                value={draft[name] ?? ""}
                onChange={(e) => {
                  setPreset("custom");
                  change(name, e.target.value);
                }}
              />
            </label>
          ))}
          {key !== "audit" && (
            <label>
              Outlet
              <select
                value={draft.outlet ?? ""}
                onChange={(e) => change("outlet", e.target.value)}
              >
                <option value="">All authorized outlets</option>
                {outlets.map((o) => (
                  <option key={o.id} value={o.id}>
                    {o.name}
                  </option>
                ))}
              </select>
            </label>
          )}
          {!dashboard && key !== "audit" && (
            <label>
              Warehouse
              <select
                value={draft.warehouse ?? ""}
                onChange={(e) => change("warehouse", e.target.value)}
              >
                <option value="">All scoped warehouses</option>
                {warehouses
                  .filter((w) => !draft.outlet || w.branchId === draft.outlet)
                  .map((w) => (
                    <option key={w.id} value={w.id}>
                      {w.name}
                    </option>
                  ))}
              </select>
            </label>
          )}
          {(dashboard || key === "sales") && (
            <label>
              Group sales by
              <select
                value={draft.group ?? "day"}
                onChange={(e) => change("group", e.target.value)}
              >
                <option value="day">Day</option>
                <option value="week">Week</option>
                <option value="month">Month</option>
              </select>
            </label>
          )}
          {key === "inventory" && (
            <label>
              Expiry horizon
              <select
                value={draft.horizon ?? "30"}
                onChange={(e) => change("horizon", e.target.value)}
              >
                {[7, 30, 60, 90].map((n) => (
                  <option key={n} value={n}>
                    {n} days
                  </option>
                ))}
              </select>
            </label>
          )}
          {key !== "audit" && !dashboard && (
            <label>
              Search
              <input
                maxLength={120}
                value={draft.search ?? ""}
                onChange={(e) => change("search", e.target.value)}
              />
            </label>
          )}
          {[
            "inventory",
            "sales",
            "stock-operations",
            "purchasing",
            "manufacturing",
          ].includes(key) && (
            <>
              <label>
                Product ID
                <input
                  inputMode="numeric"
                  pattern="[0-9]*"
                  value={draft.product ?? ""}
                  onChange={(e) => change("product", e.target.value)}
                />
              </label>
              <label>
                Category ID
                <input
                  inputMode="numeric"
                  pattern="[0-9]*"
                  value={draft.category ?? ""}
                  onChange={(e) => change("category", e.target.value)}
                />
              </label>
            </>
          )}
          {["payments", "purchasing", "sales", "margins"].includes(key) && (
            <label>
              {key === "purchasing" ? "Supplier ID" : "Customer ID"}
              <input
                inputMode="numeric"
                pattern="[0-9]*"
                value={draft.party ?? ""}
                onChange={(e) => change("party", e.target.value)}
              />
            </label>
          )}
          {key === "audit" &&
            ["actor", "action", "entity"].map((name) => (
              <label key={name}>
                {name}
                <input
                  value={draft[name] ?? ""}
                  onChange={(e) => change(name, e.target.value)}
                />
              </label>
            ))}
          <button type="submit">Apply filters</button>
        </form>
      )}
      {error && <p role="alert">{error}</p>}
      {exportError && <p role="alert">{exportError}</p>}
      {!data && !error && <p role="status">Loading report…</p>}
      {data && (
        <>
          <p>
            {outletLabel} · {data.from} through {data.to} inclusive ·{" "}
            {data.currency} · Generated{" "}
            {new Date(data.generatedAt).toLocaleString(undefined, {
              timeZone: data.timezone,
            })}
          </p>
          {(dashboard || ["inventory", "payments"].includes(key)) && (
            <p>Current-state sections reflect the report generation time.</p>
          )}
          {key === "margins" && (
            <p>
              Operational merchandise margin excludes overhead, payroll and tax.
            </p>
          )}
          {key === "payments" && (
            <p>
              Manual card and bank amounts are operator-confirmed. The payment
              period uses local posting dates.
            </p>
          )}
          {key === "reconciliation" && (
            <p>
              <Link href="/inventory">Inventory ledger details</Link> ·{" "}
              <Link href="/inventory/transfers">Transfer reconciliation</Link> ·{" "}
              <Link href="/inventory/manufacturing">
                Production reconciliation
              </Link>
            </p>
          )}
          {!dashboard && (
            <button className="report-action" onClick={() => window.print()}>
              Print current page
            </button>
          )}
          {dashboard && <DashboardKpis tables={data.tables} />}
          <div className={dashboard ? "report-dashboard" : "report-tables"}>
            {dashboardSections(data.tables, dashboard).map(([title, table]) => (
              <section
                className={
                  "settings-card report-section" +
                  (dashboard && title === "Sales trend" ? " report-wide" : "")
                }
                key={title}
              >
                <h2>{title}</h2>
                {dashboard && drillDown[title] && (
                  <Link href={"/reports/" + drillDown[title]}>
                    Open {reportNames[drillDown[title]]} report
                  </Link>
                )}
                {!dashboard && key !== "reconciliation" && (
                  <button
                    disabled={!!exporting}
                    onClick={() => void download(title)}
                    className="report-action"
                    aria-label={"Download " + title + " CSV"}
                  >
                    {exporting === title ? "Downloading…" : "Download CSV"}
                  </button>
                )}
                {dashboard &&
                  [
                    "Sales trend",
                    "Outlet sales",
                    "Product sales",
                    "Payments and refunds during period",
                  ].includes(title) && <Chart table={table} title={title} />}
                {dashboard && title === "Current expiry alerts" && (
                  <ExpiryChart table={table} />
                )}
                {!table.rows.length ? (
                  <p>No matching records.</p>
                ) : (
                  <div className="report-scroll" tabIndex={0}>
                    <table>
                      <caption className="report-sr">{title}</caption>
                      <thead>
                        <tr>
                          {table.columns.map((col) => (
                            <th key={col} scope="col">
                              {col}
                            </th>
                          ))}
                        </tr>
                      </thead>
                      <tbody>
                        {table.rows.map((row, i) => (
                          <tr key={i}>
                            {row.map((cell, j) => (
                              <td key={j}>
                                {table.columns[j] === "Receipt ID" && cell ? (
                                  <Link href={"/inventory/documents/" + cell}>
                                    Open receipt
                                  </Link>
                                ) : table.columns[j] === "Sale ID" && cell ? (
                                  <Link href={"/pos/sales?sale=" + cell}>
                                    Open sale
                                  </Link>
                                ) : table.columns[j] === "Product" &&
                                  table.productIds?.[i] ? (
                                  <span className="product-with-image">
                                    <ProductImage
                                      id={table.productIds[i]}
                                      context={context}
                                    />
                                    <span>{cell}</span>
                                  </span>
                                ) : (
                                  (cell ?? "—")
                                )}
                              </td>
                            ))}
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                )}
                {dashboard && table.more && (
                  <p>Showing a preview. Open the report for more.</p>
                )}
              </section>
            ))}
          </div>
          {!dashboard &&
            (page > 1 ||
              Object.values(data.tables).some((table) => table.more)) && (
              <nav className="report-action" aria-label="Report pages">
                <button
                  disabled={page === 1}
                  onClick={() => {
                    setData(undefined);
                    setPage(page - 1);
                  }}
                >
                  Previous
                </button>
                <span> Page {page} </span>
                <button
                  disabled={
                    page >= 10000 ||
                    !Object.values(data.tables).some((table) => table.more)
                  }
                  onClick={() => {
                    setData(undefined);
                    setPage(page + 1);
                  }}
                >
                  Next
                </button>
              </nav>
            )}
        </>
      )}
    </section>
  );
}
