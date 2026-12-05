export type Customer = {
  id: string;
  code: string;
  name: string;
  phone: string | null;
  email: string | null;
  address: string | null;
  active: boolean;
  sharedSupplier: boolean;
  version: string;
};
export type QuoteLine = {
  itemId?: string | null;
  sku: string;
  name: string;
  unit: string;
  quantity: string;
  baseQuantity: string;
  price: string;
  gross: string;
  discount: string;
  net: string;
};
export type Quote = {
  quoteId: string;
  currency: string;
  minorUnits: number;
  subtotal: string;
  discount: string;
  total: string;
  lines: QuoteLine[];
};
export type Method = "CASH" | "CARD_MANUAL" | "BANK_MANUAL";
export type Payment = { method: Method; amount: string; tender?: string };
export type PaymentRow = Payment & {
  id: string;
  direction: "IN" | "REFUND";
  change?: string;
  initial: boolean;
  returnId?: string;
};
export type Sale = {
  id: string;
  number: string;
  businessDate: string;
  warehouse: string;
  currency: string;
  total: string;
};
export type Detail = {
  sale: Sale;
  minorUnits: number;
  businessName: string;
  businessPhone?: string;
  businessAddress?: string;
  outletName: string;
  outletAddress?: string;
  customerName?: string;
  subtotal: string;
  discount: string;
  paid: string;
  outstanding: string;
  lines: QuoteLine[];
  payments: PaymentRow[];
  returns: { id: string; number: string; credit: string }[];
  issues: {
    id: string;
    sku: string;
    lot: string;
    baseQuantity: string;
    remaining: string;
    net: string;
  }[];
};
const scale = 1_000_000n;
const scaled = (value: string) => {
  if (!/^\d{1,18}(?:\.\d{1,6})?$/.test(value)) return 0n;
  const [whole = "0", fraction = ""] = value.split(".");
  return BigInt(whole) * scale + BigInt(fraction.padEnd(6, "0"));
};
export function sumMoney(values: string[]) {
  const sum = values.reduce((total, value) => total + scaled(value), 0n);
  return (
    String(sum / scale) +
    "." +
    String(sum % scale)
      .padStart(6, "0")
      .replace(/0+$/, "")
      .padEnd(1, "0")
  );
}
export function outstandingLabel(detail: Detail) {
  if (detail.outstanding.startsWith("-")) return "Credit awaiting refund";
  if (/^0(?:\.0+)?$/.test(detail.outstanding)) return "Paid in full";
  return /^0(?:\.0+)?$/.test(detail.paid) ? "Unpaid" : "Partially paid";
}
export const requestJson = (method: "POST" | "PUT", body: unknown) => ({
  method,
  body: JSON.stringify(body),
});
export const message = (error: unknown) =>
  error instanceof Error
    ? error.message
    : "The request could not be completed.";
