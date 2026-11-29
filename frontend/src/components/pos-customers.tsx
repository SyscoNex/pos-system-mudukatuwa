"use client";

import { useEffect, useState, type FormEvent } from "react";
import Link from "next/link";
import { api, type Session } from "@/lib/api/identity";
import { message, requestJson, type Customer } from "@/lib/pos";

export function PosCustomers({ session }: { session: Session }) {
  const context = session.contextVersion;
  const admin = session.memberships.some(
    (x) => x.id === session.selectedMembershipId && x.role === "ADMINISTRATOR",
  );
  const [rows, setRows] = useState<Customer[]>([]);
  const [search, setSearch] = useState("");
  const [inactive, setInactive] = useState(false);
  const [editing, setEditing] = useState<Customer | null>();
  const [revision, setRevision] = useState(0);
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);
  const [loading, setLoading] = useState(true);

  useEffect(() => {
    let live = true;
    const timer = window.setTimeout(() => {
      void api<Customer[]>(
        "/pos/customers?search=" +
          encodeURIComponent(search) +
          "&includeInactive=" +
          inactive,
        {},
        context,
      )
        .then((result) => {
          if (live) {
            setRows(result);
            setLoading(false);
          }
        })
        .catch((e: unknown) => {
          if (live) {
            setError(message(e));
            setLoading(false);
          }
        });
    }, 250);
    return () => {
      live = false;
      window.clearTimeout(timer);
    };
  }, [context, search, inactive, revision]);

  async function save(e: FormEvent<HTMLFormElement>) {
    e.preventDefault();
    const data = new FormData(e.currentTarget);
    const get = (key: string) => String(data.get(key) ?? "").trim();
    const active = admin ? data.has("active") : true;
    if (
      editing?.active &&
      !active &&
      !window.confirm("Deactivate this customer?")
    )
      return;
    setBusy(true);
    setError("");
    try {
      await api<Customer>(
        "/pos/customers" + (editing ? "/" + editing.id : ""),
        requestJson(editing ? "PUT" : "POST", {
          code: editing && !admin ? editing.code : get("code"),
          name: get("name"),
          phone: get("phone"),
          email: get("email"),
          address: get("address"),
          active,
          version: editing?.version ?? "0",
        }),
        context,
      );
      setEditing(undefined);
      setRevision((x) => x + 1);
    } catch (e) {
      setError(message(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <section className="pos-workspace">
      <div className="pos-title">
        <div>
          <span>Point of sale</span>
          <h1>Customers</h1>
        </div>
        <Link href="/pos">Checkout</Link>
      </div>
      {error && (
        <p className="auth-error" role="alert">
          {error}
        </p>
      )}
      <div className="pos-grid">
        <div className="settings-card pos-card">
          <label>
            Search by name or code
            <input value={search} onChange={(e) => setSearch(e.target.value)} />
          </label>
          {admin && (
            <label>
              <input
                type="checkbox"
                checked={inactive}
                onChange={(e) => setInactive(e.target.checked)}
              />{" "}
              Include inactive
            </label>
          )}
          <button disabled={busy} onClick={() => setEditing(null)}>
            New customer
          </button>
          {loading && <p role="status">Loading customers…</p>}
          {!loading && !rows.length && <p>No customers found.</p>}
          <ul className="pos-results">
            {rows.map((row) => (
              <li key={row.id}>
                <button
                  disabled={busy || (!admin && row.sharedSupplier)}
                  onClick={() => setEditing(row)}
                >
                  {row.name} · {row.code}{" "}
                  {row.active ? "· Active" : "· Inactive"}
                </button>
              </li>
            ))}
          </ul>
        </div>
        {editing !== undefined && (
          <div className="settings-card pos-card">
            <form key={editing?.id ?? "new"} onSubmit={(e) => void save(e)}>
              <fieldset disabled={busy}>
                <legend>{editing ? "Edit customer" : "New customer"}</legend>
                <label>
                  Code
                  <input
                    name="code"
                    maxLength={60}
                    defaultValue={editing?.code}
                    readOnly={!!editing && !admin}
                    required
                  />
                </label>
                <label>
                  Name
                  <input
                    name="name"
                    maxLength={200}
                    defaultValue={editing?.name}
                    required
                  />
                </label>
                <label>
                  Phone
                  <input
                    name="phone"
                    maxLength={50}
                    type="tel"
                    defaultValue={editing?.phone ?? ""}
                  />
                </label>
                <label>
                  Email
                  <input
                    name="email"
                    maxLength={254}
                    type="email"
                    defaultValue={editing?.email ?? ""}
                  />
                </label>
                <label>
                  Address
                  <textarea
                    name="address"
                    maxLength={700}
                    defaultValue={editing?.address ?? ""}
                  />
                </label>
                {admin && (
                  <label>
                    <input
                      name="active"
                      type="checkbox"
                      defaultChecked={editing?.active ?? true}
                    />{" "}
                    Active
                  </label>
                )}
                <div className="pos-actions">
                  <button>Save customer</button>
                  <button type="button" onClick={() => setEditing(undefined)}>
                    Cancel
                  </button>
                </div>
              </fieldset>
            </form>
          </div>
        )}
      </div>
    </section>
  );
}
