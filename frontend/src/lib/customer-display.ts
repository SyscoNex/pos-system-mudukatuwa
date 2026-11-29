export const heartbeatMs = 2_000;
export const staleMs = 6_000;
export const clearMs = 15_000;
export const completionMs = 5_000;

export type DisplayLine = {
  name: string;
  unit: string;
  quantity: string;
  price?: string;
  discount?: string;
  net?: string;
};
export type DisplayView = {
  business: string;
  logo?: string;
  state:
    | "welcome"
    | "provisional"
    | "quoted"
    | "processing"
    | "failed"
    | "uncertain"
    | "completed";
  currency: string;
  lines: DisplayLine[];
  subtotal?: string;
  discount?: string;
  total?: string;
  paid?: string;
  change?: string;
  outstanding?: string;
  minorUnits?: number;
};

export function capability() {
  return Array.from(crypto.getRandomValues(new Uint8Array(32)), (n) =>
    n.toString(16).padStart(2, "0"),
  ).join("");
}
export const validCapability = (value: unknown): value is string =>
  typeof value === "string" && /^[0-9a-f]{64}$/.test(value);
const uuid = (value: unknown): value is string =>
  typeof value === "string" &&
  /^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/.test(value);
const record = (value: unknown): Record<string, unknown> | null =>
  typeof value === "object" && value !== null && !Array.isArray(value)
    ? (value as Record<string, unknown>)
    : null;
const label = (value: unknown, max: number): value is string =>
  typeof value === "string" && value.length > 0 && value.length <= max;
const decimal = (value: unknown): value is string =>
  typeof value === "string" && /^-?\d{1,18}(?:\.\d{1,9})?$/.test(value);

export function sanitizeDisplay(
  value: unknown,
  origin: string,
): DisplayView | null {
  const v = record(value);
  if (
    !v ||
    !label(v.business, 200) ||
    typeof v.currency !== "string" ||
    !/^[A-Z]{3}$/.test(v.currency) ||
    !Array.isArray(v.lines) ||
    v.lines.length > 60 ||
    (v.state !== "welcome" &&
      v.state !== "provisional" &&
      v.state !== "quoted" &&
      v.state !== "processing" &&
      v.state !== "failed" &&
      v.state !== "uncertain" &&
      v.state !== "completed")
  )
    return null;
  const lines: DisplayLine[] = [];
  for (const row of v.lines) {
    const line = record(row);
    if (
      !line ||
      !label(line.name, 200) ||
      !label(line.unit, 100) ||
      !decimal(line.quantity)
    )
      return null;
    const next: DisplayLine = {
      name: line.name,
      unit: line.unit,
      quantity: line.quantity,
    };
    for (const key of ["price", "discount", "net"] as const) {
      if (line[key] !== undefined) {
        if (!decimal(line[key])) return null;
        next[key] = line[key];
      }
    }
    lines.push(next);
  }
  const view: DisplayView = {
    business: v.business,
    currency: v.currency,
    state: v.state,
    lines,
  };
  if (
    typeof v.logo === "string" &&
    v.logo.startsWith("blob:" + origin + "/") &&
    uuid(v.logo.slice(origin.length + 6))
  )
    view.logo = v.logo;
  for (const key of [
    "subtotal",
    "discount",
    "total",
    "paid",
    "change",
    "outstanding",
  ] as const) {
    if (v[key] !== undefined) {
      if (!decimal(v[key])) return null;
      if (
        v.state === "completed" ||
        (key !== "paid" && key !== "change" && key !== "outstanding")
      )
        view[key] = v[key];
    }
  }
  if (
    typeof v.minorUnits === "number" &&
    Number.isInteger(v.minorUnits) &&
    v.minorUnits >= 0 &&
    v.minorUnits <= 6
  )
    view.minorUnits = v.minorUnits;
  if (
    v.state === "completed" &&
    (view.total === undefined ||
      view.paid === undefined ||
      view.change === undefined ||
      view.outstanding === undefined)
  )
    return null;
  return view;
}

export type DisplayMessage = {
  version: 1;
  checkout: string;
  transaction: string;
  sender: string;
  receiver: string;
  revision: number;
  sequence: number;
  type:
    | "SNAPSHOT_REQUEST"
    | "SNAPSHOT"
    | "HEARTBEAT"
    | "ACK"
    | "CLEAR"
    | "COMPLETION";
  view?: unknown;
};

export function readMessage(
  value: unknown,
  checkout: string,
  receiver: string,
): DisplayMessage | null {
  const v = record(value);
  if (
    !v ||
    v.version !== 1 ||
    v.checkout !== checkout ||
    v.receiver !== receiver ||
    !uuid(v.checkout) ||
    !uuid(v.sender) ||
    !uuid(v.transaction) ||
    !Number.isSafeInteger(v.revision) ||
    (v.revision as number) < 0 ||
    !Number.isSafeInteger(v.sequence) ||
    (v.sequence as number) < 1 ||
    (v.type !== "SNAPSHOT_REQUEST" &&
      v.type !== "SNAPSHOT" &&
      v.type !== "HEARTBEAT" &&
      v.type !== "ACK" &&
      v.type !== "CLEAR" &&
      v.type !== "COMPLETION")
  )
    return null;
  return v as DisplayMessage;
}

export function displayFreshness(now: number, seen: number) {
  const elapsed = now - seen;
  return elapsed >= clearMs
    ? "disconnected"
    : elapsed >= staleMs
      ? "stale"
      : "connected";
}

export class DisplayReceiver {
  private readonly retired = new Set<string>();
  private transaction: string | undefined;
  private revision = -1;
  private sequence = 0;
  private needsSnapshot = true;

  private readonly checkout: string;
  private readonly receiver: string;
  private readonly origin: string;

  constructor(checkout: string, receiver: string, origin: string) {
    this.checkout = checkout;
    this.receiver = receiver;
    this.origin = origin;
  }

  resynchronize() {
    this.needsSnapshot = true;
  }

  accept(value: unknown): DisplayView | "clear" | "heartbeat" | null {
    const m = readMessage(value, this.checkout, this.receiver);
    if (
      !m ||
      m.sender !== this.checkout ||
      m.sequence <= this.sequence ||
      this.retired.has(m.transaction)
    )
      return null;
    if (m.type === "HEARTBEAT") {
      if (
        this.needsSnapshot ||
        m.transaction !== this.transaction ||
        m.revision !== this.revision
      )
        return null;
      this.sequence = m.sequence;
      return "heartbeat";
    }
    if (m.type === "CLEAR") {
      if (
        this.transaction &&
        (this.transaction !== m.transaction || m.revision < this.revision)
      )
        return null;
      this.retired.add(m.transaction);
      this.transaction = undefined;
      this.sequence = m.sequence;
      this.needsSnapshot = true;
      return "clear";
    }
    if (m.type !== "SNAPSHOT" && m.type !== "COMPLETION") return null;
    if (
      this.transaction === m.transaction &&
      (m.revision < this.revision ||
        (m.revision === this.revision && !this.needsSnapshot))
    )
      return null;
    const view = sanitizeDisplay(m.view, this.origin);
    if (!view || (m.type === "COMPLETION") !== (view.state === "completed"))
      return null;
    if (this.transaction && this.transaction !== m.transaction)
      this.retired.add(this.transaction);
    this.transaction = m.transaction;
    this.revision = m.revision;
    this.sequence = m.sequence;
    this.needsSnapshot = false;
    return view;
  }
}
