"use client";

import { ProductImage } from "./product-image";

import { useEffect, useMemo, useRef, useState, type FormEvent } from "react";
import Link from "next/link";
import { api, ApiError, type Business, type Session } from "@/lib/api/identity";
import { completionMs, type DisplayView } from "@/lib/customer-display";
import {
  message,
  outstandingLabel,
  requestJson,
  sumMoney,
  type Customer,
  type Detail,
  type Method,
  type Payment,
  type Quote,
} from "@/lib/pos";
import { useCustomerDisplay } from "./pos-display-bridge";
import { Receipt } from "./pos-sales";

type Product = {
  id: string;
  name: string;
  sku: string;
  isActive: boolean;
  saleEnabled: boolean;
};
type Unit = {
  id: string;
  unitId: string;
  sellingPrice: string | null;
  isActive: boolean;
  isSaleDefault: boolean;
};
type ProductDetail = { product: Product; units: Unit[] };
type Warehouse = {
  id: string;
  name: string;
  branchId: string;
  outletName?: string;
  isDefault?: boolean;
};
type Line = {
  id: string;
  item: ProductDetail;
  itemUnitId: string;
  quantity: string;
  override: string;
  reason: string;
  discount: string;
  discountKind: "FIXED" | "PERCENT";
};
type Discount = { kind: string; value: string };
type CheckoutCart = {
  warehouseId: string;
  customerId: string | null;
  discount?: Discount;
  discountReason: string;
  lines: {
    itemId: string;
    itemUnitId: string;
    quantity: string;
    overridePrice?: string;
    overrideReason?: string;
    discount?: Discount;
  }[];
};
type Operation = {
  operationId: string;
  cart: CheckoutCart;
  quoteId: string;
  confirmedTotal: string;
  payments: Payment[];
};

export function PosCashier({
  session,
  business,
}: {
  session: Session;
  business: Business;
}) {
  const context = session.contextVersion;
  const admin = session.memberships.some(
    (x) => x.id === session.selectedMembershipId && x.role === "ADMINISTRATOR",
  );
  const cashier = session.memberships.some(
    (x) => x.id === session.selectedMembershipId && x.role === "CASHIER",
  );
  const [warehouses, setWarehouses] = useState<Warehouse[]>([]);
  const [warehouse, setWarehouse] = useState("");
  const [products, setProducts] = useState<Product[]>([]);
  const [units, setUnits] = useState<Record<string, string>>({});
  const [search, setSearch] = useState("");
  const [customers, setCustomers] = useState<Pick<Customer, "id" | "name">[]>(
    [],
  );
  const [customer, setCustomer] = useState("");
  const [customerSearch, setCustomerSearch] = useState("");
  const [lines, setLines] = useState<Line[]>([]);
  const [reason, setReason] = useState("");
  const [discount, setDiscount] = useState("");
  const [discountKind, setDiscountKind] = useState("FIXED");
  const [quote, setQuote] = useState<Quote>();
  const [payments, setPayments] = useState<Payment[]>([]);
  const [receipt, setReceipt] = useState<Detail>();
  const [pending, setPending] = useState<Operation>();
  const pendingScope =
    session.user.publicId +
    ":" +
    session.absoluteExpiresAt +
    ":" +
    session.selectedMembershipId +
    ":" +
    context;
  const [transaction, setTransaction] = useState("");
  const [state, setState] = useState<DisplayView["state"]>("welcome");
  const [logo, setLogo] = useState<string>();
  const [error, setError] = useState("");
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const scan = useRef<HTMLInputElement>(null);
  const completed = useRef<number | undefined>(undefined);
  const inFlight = useRef(false);

  useEffect(() => {
    let live = true;
    void Promise.all([
      api<Warehouse[]>("/inventory/warehouses", {}, context),
      api<Product[]>("/catalog/products", {}, context),
      api<{ id: string; name: string }[]>("/catalog/units", {}, context),
    ])
      .then(([ws, ps, us]) => {
        if (!live) return;
        setTransaction(crypto.randomUUID());
        try {
          const saved = sessionStorage.getItem("conex360.pos.pending");
          if (saved) {
            const pending = JSON.parse(saved) as {
              scope?: string;
              operation?: Operation;
            };
            if (
              pending.scope === pendingScope &&
              pending.operation?.operationId
            ) {
              setPending(pending.operation);
              setState("uncertain");
              setError(
                "An earlier checkout is unresolved. Check or retry the original operation.",
              );
            } else sessionStorage.removeItem("conex360.pos.pending");
          }
        } catch {
          /* Hardened browser storage may be unavailable. */
        }
        setWarehouses(ws);
        const oneOutlet = ws.every((w) => w.branchId === ws[0]?.branchId);
        setWarehouse(
          (oneOutlet ? ws.find((w) => w.isDefault)?.id : undefined) ??
            (ws.length === 1 ? ws[0]!.id : ""),
        );
        setProducts(ps.filter((p) => p.isActive && p.saleEnabled));
        setUnits(Object.fromEntries(us.map((u) => [u.id, u.name])));
        setLoading(false);
        scan.current?.focus();
      })
      .catch((e: unknown) => {
        if (live) {
          setError(message(e));
          setLoading(false);
        }
      });
    return () => {
      live = false;
      window.clearTimeout(completed.current);
    };
  }, [context, pendingScope]);

  useEffect(() => {
    if (!business.logoKey) return;
    const controller = new AbortController();
    let url: string | undefined;
    void fetch("/api/v1/business/logo?context=" + encodeURIComponent(context), {
      cache: "no-store",
      credentials: "same-origin",
      signal: controller.signal,
    })
      .then(async (response) => {
        if (!response.ok) return;
        const blob = await response.blob();
        if (
          controller.signal.aborted ||
          !["image/png", "image/jpeg", "image/webp"].includes(blob.type)
        )
          return;
        url = URL.createObjectURL(blob);
        setLogo(url);
      })
      .catch(() => {});
    return () => {
      controller.abort();
      if (url) URL.revokeObjectURL(url);
    };
  }, [business.logoKey, context]);

  useEffect(() => {
    let live = true;
    const timer = window.setTimeout(() => {
      void api<Pick<Customer, "id" | "name">[]>(
        "/pos/customers?search=" + encodeURIComponent(customerSearch),
        {},
        context,
      )
        .then((rows) => {
          if (live)
            setCustomers((old) => {
              const selected = old.find((x) => x.id === customer);
              return selected && !rows.some((x) => x.id === customer)
                ? [selected, ...rows]
                : rows;
            });
        })
        .catch(() => {});
    }, 250);
    return () => {
      live = false;
      window.clearTimeout(timer);
    };
  }, [context, customerSearch, customer]);

  const view = useMemo<DisplayView>(() => {
    const amounts =
      state === "welcome" ? undefined : state === "completed" ? receipt : quote;
    const displayLines =
      amounts?.lines.map(({ name, unit, quantity, price, discount, net }) => ({
        name,
        unit,
        quantity,
        price,
        discount,
        net,
      })) ??
      lines
        .filter((line) => /^\d{1,15}(?:\.\d{1,9})?$/.test(line.quantity))
        .map((line) => ({
          name: line.item.product.name,
          quantity: line.quantity,
          unit:
            units[
              line.item.units.find((u) => u.id === line.itemUnitId)?.unitId ??
                ""
            ] ?? "Unit",
        }));
    return {
      business: business.displayName,
      logo,
      state: state === "provisional" && lines.length === 0 ? "welcome" : state,
      currency: business.currencyCode,
      lines: state === "welcome" ? [] : displayLines,
      ...(amounts
        ? {
            subtotal: amounts.subtotal,
            discount: amounts.discount,
            total: "sale" in amounts ? amounts.sale.total : amounts.total,
            minorUnits: amounts.minorUnits,
          }
        : {}),
      ...(state === "completed" && receipt
        ? {
            paid: receipt.paid,
            outstanding: receipt.outstanding,
            change: sumMoney(receipt.payments.map((p) => p.change ?? "0")),
          }
        : {}),
    };
  }, [
    state,
    receipt,
    quote,
    lines,
    units,
    business.displayName,
    business.currencyCode,
    logo,
  ]);
  const display = useCustomerDisplay(view, transaction, context);

  function invalidate() {
    setQuote(undefined);
    setState("provisional");
    setPayments([]);
    setError("");
  }

  function add(detail: ProductDetail, unitId?: string) {
    const available = detail.units.filter(
      (u) => u.isActive && u.sellingPrice !== null,
    );
    const unit = unitId
      ? available.find((u) => u.id === unitId)
      : (available.find((u) => u.isSaleDefault) ?? available[0]);
    if (!detail.product.saleEnabled || !unit)
      throw new Error("This product unit has no active selling price.");
    invalidate();
    setLines((old) => {
      const same = old.find(
        (x) =>
          x.item.product.id === detail.product.id &&
          x.itemUnitId === unit.id &&
          !x.override &&
          !x.discount &&
          /^\d{1,14}$/.test(x.quantity),
      );
      return same
        ? old.map((x) =>
            x === same
              ? { ...x, quantity: String(BigInt(x.quantity) + 1n) }
              : x,
          )
        : [
            ...old,
            {
              id: crypto.randomUUID(),
              item: detail,
              itemUnitId: unit.id,
              quantity: "1",
              override: "",
              reason: "",
              discount: "",
              discountKind: "FIXED",
            },
          ];
    });
    setSearch("");
    scan.current?.focus();
  }

  async function scanProduct(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!search.trim() || inFlight.current) return;
    inFlight.current = true;
    try {
      const exact = await api<{
        detail: ProductDetail;
        matchedItemUnitId: string;
      }>("/catalog/barcode?value=" + encodeURIComponent(search), {}, context);
      add(exact.detail, exact.matchedItemUnitId);
    } catch (e) {
      setError(
        e instanceof ApiError && e.status === 404
          ? "Barcode not found. Search by name or SKU and select a result."
          : message(e),
      );
    } finally {
      inFlight.current = false;
    }
  }

  function changeLine(id: string, patch: Partial<Line>) {
    invalidate();
    setLines((old) =>
      old.map((line) => (line.id === id ? { ...line, ...patch } : line)),
    );
  }

  const cart: CheckoutCart = {
    warehouseId: warehouse,
    customerId: customer || null,
    discountReason: reason,
    discount: discount ? { kind: discountKind, value: discount } : undefined,
    lines: lines.map((line) => ({
      itemId: line.item.product.id,
      itemUnitId: line.itemUnitId,
      quantity: line.quantity,
      overridePrice: line.override || undefined,
      overrideReason: line.reason || undefined,
      discount: line.discount
        ? { kind: line.discountKind, value: line.discount }
        : undefined,
    })),
  };

  async function getQuote() {
    setBusy(true);
    setError("");
    try {
      const result = await api<Quote>(
        "/pos/quote",
        requestJson("POST", cart),
        context,
      );
      setQuote(result);
      setState("quoted");
      setPayments(
        !/^0(?:\.0+)?$/.test(result.total)
          ? [{ method: "CASH", amount: result.total, tender: result.total }]
          : [],
      );
    } catch (e) {
      setState("failed");
      setError(message(e));
    } finally {
      setBusy(false);
    }
  }

  function forgetPending() {
    try {
      sessionStorage.removeItem("conex360.pos.pending");
    } catch {
      /* Storage may be disabled. */
    }
    setPending(undefined);
  }

  function confirm(result: Detail) {
    setReceipt(result);
    forgetPending();
    setState("completed");
    window.clearTimeout(completed.current);
    completed.current = window.setTimeout(() => {
      setTransaction(crypto.randomUUID());
      setState("welcome");
    }, completionMs);
  }

  async function checkout(op: Operation, check = false) {
    if (inFlight.current) return;
    inFlight.current = true;
    setBusy(true);
    setPending(op);
    try {
      sessionStorage.setItem(
        "conex360.pos.pending",
        JSON.stringify({ scope: pendingScope, operation: op }),
      );
    } catch {
      /* This tab can still retry in memory. */
    }
    setError("");
    setState("processing");
    try {
      const result = check
        ? await api<Detail>(
            "/pos/checkout-results/" + op.operationId,
            {},
            context,
          )
        : await api<Detail>("/pos/sales", requestJson("POST", op), context);
      confirm(result);
    } catch (e) {
      if (
        !check &&
        e instanceof ApiError &&
        [400, 403, 404, 409, 422].includes(e.status)
      ) {
        forgetPending();
        setState("failed");
        if (e.status === 409) setQuote(undefined);
      } else setState("uncertain");
      setError(
        check && e instanceof ApiError && e.status === 404
          ? "No completed sale was found yet. Retry the original checkout with the same operation ID."
          : message(e),
      );
    } finally {
      setBusy(false);
      inFlight.current = false;
    }
  }

  function reset() {
    window.clearTimeout(completed.current);
    setReceipt(undefined);
    setLines([]);
    setCustomer("");
    setDiscount("");
    setReason("");
    invalidate();
    setSearch("");
    setTransaction(crypto.randomUUID());
    setState("welcome");
    window.requestAnimationFrame(() => scan.current?.focus());
  }

  const matches = search.trim().length
    ? products
        .filter((p) =>
          (p.name + " " + p.sku)
            .toLowerCase()
            .includes(search.trim().toLowerCase()),
        )
        .slice(0, 12)
    : [];

  return (
    <section className="pos-workspace">
      <div className="pos-title">
        <div>
          <span>Point of sale</span>
          <h1>Cashier checkout</h1>
        </div>
        <div>
          {!cashier && <Link href="/pos/sales">Sales history</Link>}
          <button type="button" disabled={loading} onClick={display.open}>
            Open Customer Display
          </button>
        </div>
      </div>
      {display.notice && <p role="status">{display.notice}</p>}
      {error && (
        <p className="auth-error" role="alert">
          {error}
        </p>
      )}
      {loading && <p role="status">Loading checkout…</p>}
      {!loading && !warehouses.length && (
        <p>
          No authorized selling warehouse. Select an assigned outlet or ask an
          Administrator for access.
        </p>
      )}
      {receipt ? (
        <div className="settings-card pos-card">
          <h2>Sale recorded</h2>
          <p>{outstandingLabel(receipt)}</p>
          <Receipt detail={receipt} />
          <div className="pos-actions">
            <button onClick={() => window.print()}>Print receipt</button>
            <button onClick={reset}>New sale</button>
          </div>
        </div>
      ) : (
        !!warehouses.length && (
          <div className="pos-grid">
            <div className="settings-card pos-card">
              <fieldset disabled={busy || !!pending}>
                <legend>Cart</legend>
                <label>
                  Selling warehouse
                  <select
                    value={warehouse}
                    onChange={(e) => {
                      setWarehouse(e.target.value);
                      invalidate();
                    }}
                  >
                    <option value="">Select warehouse</option>
                    {warehouses.map((w) => (
                      <option key={w.id} value={w.id}>
                        {w.outletName ? w.outletName + " · " : ""}
                        {w.name}
                      </option>
                    ))}
                  </select>
                </label>
                <form onSubmit={(e) => void scanProduct(e)}>
                  <label>
                    Search products or scan barcode
                    <input
                      ref={scan}
                      value={search}
                      onChange={(e) => setSearch(e.target.value)}
                      placeholder="Product name, SKU or barcode"
                      autoComplete="off"
                    />
                  </label>
                  <button type="submit">Find exact barcode</button>
                </form>
                {matches.length > 0 && (
                  <ul className="pos-results">
                    {matches.map((p) => (
                      <li key={p.id}>
                        <button
                          type="button"
                          onClick={() => {
                            if (inFlight.current) return;
                            inFlight.current = true;
                            void api<ProductDetail>(
                              "/catalog/products/" + p.id,
                              {},
                              context,
                            )
                              .then((d) => add(d))
                              .catch((e: unknown) => setError(message(e)))
                              .finally(() => {
                                inFlight.current = false;
                              });
                          }}
                        >
                          <span className="product-with-image">
                            <ProductImage id={p.id} context={context} />
                            <span>
                              {p.name} · {p.sku}
                            </span>
                          </span>
                        </button>
                      </li>
                    ))}
                  </ul>
                )}
                {!lines.length && <p>Your cart is empty.</p>}
                {lines.map((line, index) => (
                  <div className="pos-line" key={line.id}>
                    <div>
                      <span className="product-with-image">
                        <ProductImage
                          id={line.item.product.id}
                          context={context}
                        />
                        <strong>{line.item.product.name}</strong>
                      </span>
                      <p>
                        {line.item.product.sku} · {business.currencyCode}{" "}
                        {
                          line.item.units.find((u) => u.id === line.itemUnitId)
                            ?.sellingPrice
                        }
                      </p>
                    </div>
                    <label>
                      Quantity
                      <input
                        aria-label={"Quantity " + (index + 1)}
                        inputMode="decimal"
                        value={line.quantity}
                        onChange={(e) =>
                          changeLine(line.id, { quantity: e.target.value })
                        }
                      />
                    </label>
                    <label>
                      Unit
                      <select
                        value={line.itemUnitId}
                        onChange={(e) =>
                          changeLine(line.id, { itemUnitId: e.target.value })
                        }
                      >
                        {line.item.units
                          .filter((u) => u.isActive && u.sellingPrice !== null)
                          .map((u) => (
                            <option value={u.id} key={u.id}>
                              {units[u.unitId] ?? "Unit"}
                            </option>
                          ))}
                      </select>
                    </label>
                    <button
                      type="button"
                      onClick={() => {
                        invalidate();
                        setLines((old) => old.filter((x) => x.id !== line.id));
                      }}
                    >
                      Remove
                    </button>
                    {admin && (
                      <details>
                        <summary>Line price or discount</summary>
                        <label>
                          Override price
                          <input
                            inputMode="decimal"
                            value={line.override}
                            onChange={(e) =>
                              changeLine(line.id, { override: e.target.value })
                            }
                          />
                        </label>
                        <label>
                          Override reason
                          <input
                            maxLength={200}
                            value={line.reason}
                            onChange={(e) =>
                              changeLine(line.id, { reason: e.target.value })
                            }
                          />
                        </label>
                        <label>
                          Discount type
                          <select
                            value={line.discountKind}
                            onChange={(e) =>
                              changeLine(line.id, {
                                discountKind: e.target
                                  .value as Line["discountKind"],
                              })
                            }
                          >
                            <option>FIXED</option>
                            <option>PERCENT</option>
                          </select>
                        </label>
                        <label>
                          Line discount
                          <input
                            inputMode="decimal"
                            value={line.discount}
                            onChange={(e) =>
                              changeLine(line.id, { discount: e.target.value })
                            }
                          />
                        </label>
                      </details>
                    )}
                  </div>
                ))}
                {lines.length > 0 && (
                  <button type="button" onClick={reset}>
                    Cancel cart
                  </button>
                )}
              </fieldset>
            </div>
            <div className="settings-card pos-card">
              <fieldset disabled={busy || !!pending}>
                <legend>Payment</legend>
                <label>
                  Find customer
                  <input
                    value={customerSearch}
                    onChange={(e) => setCustomerSearch(e.target.value)}
                  />
                </label>
                <label>
                  Customer
                  <select
                    value={customer}
                    onChange={(e) => {
                      setCustomer(e.target.value);
                      invalidate();
                    }}
                  >
                    <option value="">Walk-in customer</option>
                    {customers.map((c) => (
                      <option key={c.id} value={c.id}>
                        {c.name}
                      </option>
                    ))}
                  </select>
                </label>
                {!cashier && (
                  <Link
                    href="/settings/customers"
                    target="_blank"
                    rel="noopener"
                  >
                    Manage customers
                  </Link>
                )}
                {admin && (
                  <details>
                    <summary>Discount settings</summary>
                    <label>
                      Order discount type
                      <select
                        value={discountKind}
                        onChange={(e) => {
                          setDiscountKind(e.target.value);
                          invalidate();
                        }}
                      >
                        <option>FIXED</option>
                        <option>PERCENT</option>
                      </select>
                    </label>
                    <label>
                      Order discount
                      <input
                        inputMode="decimal"
                        value={discount}
                        onChange={(e) => {
                          setDiscount(e.target.value);
                          invalidate();
                        }}
                      />
                    </label>
                    <label>
                      Reason for discounts
                      <input
                        maxLength={200}
                        value={reason}
                        onChange={(e) => {
                          setReason(e.target.value);
                          invalidate();
                        }}
                      />
                    </label>
                  </details>
                )}
                {!quote ? (
                  <button
                    disabled={!warehouse || !lines.length}
                    onClick={() => void getQuote()}
                  >
                    Review checkout
                  </button>
                ) : (
                  <>
                    <dl className="pos-totals">
                      <div>
                        <dt>Subtotal</dt>
                        <dd>
                          {quote.currency} {quote.subtotal}
                        </dd>
                      </div>
                      <div>
                        <dt>Discount</dt>
                        <dd>{quote.discount}</dd>
                      </div>
                      <div>
                        <dt>Payable</dt>
                        <dd>
                          {quote.currency} {quote.total}
                        </dd>
                      </div>
                    </dl>
                    {payments.map((payment, index) => (
                      <div className="pos-payment" key={index}>
                        <label>
                          Method
                          <select
                            value={payment.method}
                            onChange={(e) =>
                              setPayments((rows) =>
                                rows.map((p, i) =>
                                  i === index
                                    ? {
                                        ...p,
                                        method: e.target.value as Method,
                                        tender:
                                          e.target.value === "CASH"
                                            ? p.amount
                                            : undefined,
                                      }
                                    : p,
                                ),
                              )
                            }
                          >
                            <option value="CASH">Cash</option>
                            <option value="CARD_MANUAL">Card (manual)</option>
                            <option value="BANK_MANUAL">Bank (manual)</option>
                          </select>
                        </label>
                        <label>
                          Applied amount
                          <input
                            inputMode="decimal"
                            value={payment.amount}
                            onChange={(e) =>
                              setPayments((rows) =>
                                rows.map((p, i) =>
                                  i === index
                                    ? { ...p, amount: e.target.value }
                                    : p,
                                ),
                              )
                            }
                          />
                        </label>
                        {payment.method === "CASH" && (
                          <label>
                            Tendered cash
                            <input
                              inputMode="decimal"
                              value={payment.tender ?? ""}
                              onChange={(e) =>
                                setPayments((rows) =>
                                  rows.map((p, i) =>
                                    i === index
                                      ? { ...p, tender: e.target.value }
                                      : p,
                                  ),
                                )
                              }
                            />
                          </label>
                        )}
                        <button
                          onClick={() =>
                            setPayments((rows) =>
                              rows.filter((_, i) => i !== index),
                            )
                          }
                        >
                          Remove payment
                        </button>
                      </div>
                    ))}
                    <div className="pos-actions">
                      <button
                        disabled={payments.length >= 8}
                        onClick={() =>
                          setPayments((rows) => [
                            ...rows,
                            { method: "CARD_MANUAL", amount: "" },
                          ])
                        }
                      >
                        Add payment
                      </button>
                      <button
                        onClick={() => {
                          if (
                            !window.confirm(
                              "Post this sale and record the entered payments?",
                            )
                          )
                            return;
                          void checkout({
                            operationId: crypto.randomUUID(),
                            cart,
                            quoteId: quote.quoteId,
                            confirmedTotal: quote.total,
                            payments,
                          });
                        }}
                      >
                        Confirm sale
                      </button>
                    </div>
                  </>
                )}
              </fieldset>
              {pending && (
                <div className="pos-actions">
                  <button
                    disabled={busy}
                    onClick={() => void checkout(pending, true)}
                  >
                    Check original sale
                  </button>
                  <button
                    disabled={busy}
                    onClick={() => void checkout(pending)}
                  >
                    Retry original checkout
                  </button>
                </div>
              )}
            </div>
          </div>
        )
      )}
    </section>
  );
}
