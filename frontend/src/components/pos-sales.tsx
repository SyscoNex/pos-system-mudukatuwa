"use client";

import { ProductImage } from "./product-image";

import { useEffect, useState, type FormEvent } from "react";
import Link from "next/link";
import { api, ApiError, type Session } from "@/lib/api/identity";
import {
  message,
  outstandingLabel,
  requestJson,
  type Detail,
  type Method,
  type Sale,
} from "@/lib/pos";

export function Receipt({ detail }: { detail: Detail }) {
  return (
    <article className="pos-receipt">
      <h2>{detail.businessName}</h2>
      <p>
        {detail.businessAddress} {detail.businessPhone}
      </p>
      <p>
        {detail.outletName} · {detail.outletAddress}
      </p>
      <p>
        <strong>{detail.sale.number}</strong> · {detail.sale.businessDate}
      </p>
      {detail.customerName && <p>Customer {detail.customerName}</p>}
      <table>
        <thead>
          <tr>
            <th>Item</th>
            <th>Amount</th>
          </tr>
        </thead>
        <tbody>
          {detail.lines.map((line, i) => (
            <tr key={i}>
              <td>
                {line.name}
                <br />
                {line.quantity} {line.unit} × {line.price}
                {!/^0(?:\.0+)?$/.test(line.discount) && (
                  <>
                    <br />
                    Discount {line.discount}
                  </>
                )}
              </td>
              <td>{line.net}</td>
            </tr>
          ))}
        </tbody>
      </table>
      <p>
        Subtotal {detail.subtotal} · Discount {detail.discount}
      </p>
      <p>
        <strong>
          Total {detail.sale.currency} {detail.sale.total}
        </strong>
      </p>
      {detail.payments
        .filter((p) => p.initial)
        .map((p) => (
          <p key={p.id}>
            {p.method.replaceAll("_", " ")} {p.amount}
            {p.tender != null && (
              <>
                {" "}
                · Tender {p.tender} · Change {p.change}
              </>
            )}
          </p>
        ))}
      <p>Outstanding on original receipt {detail.outstanding}</p>
      <p>Thank you for shopping with us.</p>
    </article>
  );
}

const fields = (e: FormData, key: string) => String(e.get(key) ?? "");
function MethodField() {
  return (
    <label>
      Method
      <select name="method">
        <option value="CASH">Cash</option>
        <option value="CARD_MANUAL">Card (manual)</option>
        <option value="BANK_MANUAL">Bank (manual)</option>
      </select>
    </label>
  );
}

export function PosSales({ session }: { session: Session }) {
  const context = session.contextVersion;
  const admin = session.memberships.some(
    (x) => x.id === session.selectedMembershipId && x.role === "ADMINISTRATOR",
  );
  const [search, setSearch] = useState("");
  const [before, setBefore] = useState("");
  const [sales, setSales] = useState<Sale[]>([]);
  const [selected, setSelected] = useState<Detail>();
  const [error, setError] = useState("");
  useEffect(() => {
    const id = new URLSearchParams(window.location.search).get("sale");
    if (!id || !/^[1-9][0-9]{0,19}$/.test(id)) return;
    const abort = new AbortController();
    void api<Detail>("/pos/sales/" + id, { signal: abort.signal }, context)
      .then(setSelected)
      .catch((error: unknown) => {
        if (!abort.signal.aborted) setError(message(error));
      });
    return () => abort.abort();
  }, [context]);
  const [print, setPrint] = useState<Detail>();
  const [busy, setBusy] = useState(false);
  const [loading, setLoading] = useState(true);

  const [notice, setNotice] = useState("");
  const [pending, setPending] = useState<{ path: string; data: unknown }>();
  const [condition, setCondition] = useState("HOLD");
  const [selectedIssues, setSelectedIssues] = useState<Record<string, string>>(
    {},
  );

  useEffect(() => {
    let live = true;
    const timer = window.setTimeout(() => {
      void api<Sale[]>(
        "/pos/sales?search=" +
          encodeURIComponent(search) +
          (before ? "&before=" + before : ""),
        {},
        context,
      )
        .then((rows) => {
          if (live) {
            setSales(rows);
            setLoading(false);
          }
        })
        .catch((e: unknown) => {
          if (live) {
            setError(message(e));
            setLoading(false);
          }
        });
    }, 200);
    return () => {
      live = false;
      window.clearTimeout(timer);
    };
  }, [context, search, before]);

  async function select(id: string) {
    setBusy(true);
    setError("");
    setNotice("");
    setPrint(undefined);
    setSelectedIssues({});
    try {
      setSelected(await api<Detail>("/pos/sales/" + id, {}, context));
    } catch (e) {
      setError(message(e));
    } finally {
      setBusy(false);
    }
  }

  async function send(path: string, data: unknown) {
    setBusy(true);
    setPending({ path, data });
    setError("");
    setNotice("");
    try {
      setSelected(await api<Detail>(path, requestJson("POST", data), context));
      setPending(undefined);
      setSelectedIssues({});
      setNotice("Record posted.");
    } catch (e) {
      if (e instanceof ApiError && [400, 403, 404, 409, 422].includes(e.status))
        setPending(undefined);
      setError(message(e));
    } finally {
      setBusy(false);
    }
  }

  async function reprint() {
    if (!selected) return;
    setBusy(true);
    try {
      const original = await api<Detail>(
        "/pos/sales/" + selected.sale.id + "/reprint",
        requestJson("POST", {}),
        context,
      );
      setPrint(original);
      window.setTimeout(() => window.print(), 100);
    } catch (e) {
      setError(message(e));
    } finally {
      setBusy(false);
    }
  }

  function pay(e: FormEvent<HTMLFormElement>, refund: boolean) {
    e.preventDefault();
    if (
      !selected ||
      busy ||
      pending ||
      !window.confirm(
        refund
          ? "Record this manually confirmed refund?"
          : "Record this payment?",
      )
    )
      return;
    const data = new FormData(e.currentTarget);
    const method = fields(data, "method") as Method;
    void send("/pos/sales/" + selected.sale.id + "/payments", {
      operationId: crypto.randomUUID(),
      payment: {
        method,
        amount: fields(data, "amount"),
        tender:
          !refund && method === "CASH" ? fields(data, "tender") : undefined,
      },
      ...(refund
        ? { returnId: fields(data, "return"), reason: fields(data, "reason") }
        : {}),
    });
  }

  return (
    <section className="pos-workspace">
      <div className="pos-title">
        <div>
          <span>Point of sale</span>
          <h1>Sales history</h1>
        </div>
        <Link href="/pos">Back to checkout</Link>
      </div>
      {error && (
        <p className="auth-error" role="alert">
          {error}
        </p>
      )}
      {notice && <p role="status">{notice}</p>}
      <div className="pos-grid">
        <div className="settings-card pos-card">
          <label>
            Search sales by number
            <input
              value={search}
              onChange={(e) => {
                setSearch(e.target.value);
                setBefore("");
              }}
            />
          </label>
          {loading && <p role="status">Loading sales…</p>}
          {!loading && !sales.length && <p>No sales found.</p>}
          <ul className="pos-results">
            {sales.map((sale) => (
              <li key={sale.id}>
                <button
                  disabled={busy || !!pending}
                  onClick={() => void select(sale.id)}
                >
                  <strong>{sale.number}</strong> · {sale.businessDate} ·{" "}
                  {sale.warehouse} · {sale.currency} {sale.total}
                </button>
              </li>
            ))}
          </ul>
          {before && (
            <button onClick={() => setBefore("")}>Newest sales</button>
          )}
          {sales.length === 100 && (
            <button onClick={() => setBefore(sales.at(-1)?.id ?? "")}>
              Older sales
            </button>
          )}
        </div>
        {selected && (
          <div className="settings-card pos-card">
            <h2>{selected.sale.number}</h2>
            <p>
              {selected.businessName} · {selected.outletName} ·{" "}
              {selected.sale.businessDate}
            </p>
            {selected.customerName && <p>Customer {selected.customerName}</p>}
            <p>
              {outstandingLabel(selected)} · Balance {selected.sale.currency}{" "}
              {selected.outstanding}
            </p>
            <table>
              <thead>
                <tr>
                  <th>Item</th>
                  <th>Quantity</th>
                  <th>Net</th>
                </tr>
              </thead>
              <tbody>
                {selected.lines.map((line, i) => (
                  <tr key={i}>
                    <td>
                      <span className="product-with-image">
                        <ProductImage
                          id={line.itemId ?? undefined}
                          context={context}
                        />
                        <span>{line.name}</span>
                      </span>
                    </td>
                    <td>
                      {line.quantity} {line.unit}
                    </td>
                    <td>{line.net}</td>
                  </tr>
                ))}
              </tbody>
            </table>
            <button disabled={busy || !!pending} onClick={() => void reprint()}>
              Reprint original receipt
            </button>
            {print && <Receipt detail={print} />}
            <p>
              Net payments {selected.paid} · Original total{" "}
              {selected.sale.total}
            </p>
            <ul>
              {selected.payments.map((p) => (
                <li key={p.id}>
                  {p.direction === "REFUND"
                    ? "Refund"
                    : p.initial
                      ? "At checkout"
                      : "Later payment"}{" "}
                  · {p.method} · {p.amount}
                </li>
              ))}
            </ul>
            <ul>
              {selected.returns.map((r) => (
                <li key={r.id}>
                  {r.number} · Return credit {r.credit}
                </li>
              ))}
            </ul>
            {pending && (
              <button
                disabled={busy}
                onClick={() => void send(pending.path, pending.data)}
              >
                Retry original operation
              </button>
            )}
            <fieldset disabled={busy || !!pending}>
              <legend>Sale actions</legend>
              {!selected.outstanding.startsWith("-") &&
                !/^0(?:\.0+)?$/.test(selected.outstanding) && (
                  <details>
                    <summary>Record payment</summary>
                    <form onSubmit={(e) => pay(e, false)}>
                      <MethodField />
                      <label>
                        Amount
                        <input name="amount" inputMode="decimal" required />
                      </label>
                      <label>
                        Cash tender (cash only)
                        <input name="tender" inputMode="decimal" />
                      </label>
                      <button>Record payment</button>
                    </form>
                  </details>
                )}
              {admin &&
                selected.issues.some(
                  (i) => !/^0(?:\.0+)?$/.test(i.remaining),
                ) && (
                  <details>
                    <summary>Post original-sale return</summary>
                    <form
                      onSubmit={(e) => {
                        e.preventDefault();
                        if (
                          busy ||
                          pending ||
                          !window.confirm(
                            "Post this return into the selected condition?",
                          )
                        )
                          return;
                        const data = new FormData(e.currentTarget);
                        void send(
                          "/pos/sales/" + selected.sale.id + "/returns",
                          {
                            operationId: crypto.randomUUID(),
                            reason: fields(data, "reason"),
                            lines: Object.entries(selectedIssues)
                              .filter(([, quantity]) => !!quantity)
                              .map(([issueId, baseQuantity]) => ({
                                issueId,
                                baseQuantity,
                                condition,
                              })),
                          },
                        );
                      }}
                    >
                      {selected.issues
                        .filter((i) => !/^0(?:\.0+)?$/.test(i.remaining))
                        .map((i) => (
                          <label key={i.id}>
                            {i.sku} · {i.lot} · {i.remaining} base units
                            returnable
                            <input
                              value={selectedIssues[i.id] ?? ""}
                              onChange={(e) =>
                                setSelectedIssues((v) => ({
                                  ...v,
                                  [i.id]: e.target.value,
                                }))
                              }
                              inputMode="decimal"
                              placeholder="Return quantity in base units"
                            />
                          </label>
                        ))}
                      <label>
                        Disposition
                        <select
                          value={condition}
                          onChange={(e) => setCondition(e.target.value)}
                        >
                          <option>HOLD</option>
                          <option>DAMAGED</option>
                          <option>AVAILABLE</option>
                        </select>
                      </label>
                      <label>
                        Reason
                        <input name="reason" maxLength={200} required />
                      </label>
                      <button>Post return</button>
                    </form>
                  </details>
                )}
              {admin &&
                selected.returns.length > 0 &&
                selected.outstanding.startsWith("-") && (
                  <details>
                    <summary>Record refund</summary>
                    <form onSubmit={(e) => pay(e, true)}>
                      <label>
                        Return
                        <select name="return" required>
                          {selected.returns.map((r) => (
                            <option key={r.id} value={r.id}>
                              {r.number} · {r.credit}
                            </option>
                          ))}
                        </select>
                      </label>
                      <MethodField />
                      <label>
                        Amount
                        <input name="amount" inputMode="decimal" required />
                      </label>
                      <label>
                        Reason
                        <input name="reason" maxLength={200} required />
                      </label>
                      <button>Record refund</button>
                    </form>
                  </details>
                )}
            </fieldset>
          </div>
        )}
      </div>
    </section>
  );
}
