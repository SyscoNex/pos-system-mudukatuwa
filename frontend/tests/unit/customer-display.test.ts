import assert from "node:assert/strict";
import test from "node:test";
import {
  capability,
  DisplayReceiver,
  displayFreshness,
  sanitizeDisplay,
} from "../../src/lib/customer-display.ts";

const origin = "https://pos.example.invalid";
const checkout = "00000000-0000-4000-8000-000000000001";
const receiver = "00000000-0000-4000-8000-000000000002";
const first = "00000000-0000-4000-8000-000000000003";
const second = "00000000-0000-4000-8000-000000000004";
const view = {
  business: "Example",
  currency: "LKR",
  state: "quoted",
  lines: [
    {
      name: "Oil",
      unit: "Bottle",
      quantity: "2",
      price: "100",
      net: "200",
      cost: "14",
    },
  ],
  total: "200",
  customer: "private",
  paid: "200",
};
const msg = (sequence: number, patch = {}) => ({
  version: 1,
  checkout,
  receiver,
  sender: checkout,
  transaction: first,
  revision: 1,
  type: "SNAPSHOT",
  sequence,
  view,
  ...patch,
});

test("display accepts only allowlisted state from the paired cashier", () => {
  assert.match(capability(), /^[a-f0-9]{64}$/);
  assert.notEqual(capability(), capability());
  assert.deepEqual(sanitizeDisplay(view, origin), {
    business: "Example",
    currency: "LKR",
    state: "quoted",
    total: "200",
    lines: [
      { name: "Oil", unit: "Bottle", quantity: "2", price: "100", net: "200" },
    ],
  });
  assert.equal(sanitizeDisplay({ ...view, state: "completed" }, origin), null);
  assert.equal(
    sanitizeDisplay({ ...view, logo: "https://other.invalid/track" }, origin)
      ?.logo,
    undefined,
  );
  const display = new DisplayReceiver(checkout, receiver, origin);
  assert.equal(display.accept(msg(1, { checkout: second })), null);
  assert.equal(display.accept(msg(1, { receiver: second })), null);
  assert.equal(display.accept(msg(1, { sender: second })), null);
  assert.equal(display.accept(msg(1, { type: "COMPLETION" })), null);
  assert.ok(display.accept(msg(1)));
  assert.equal(display.accept(msg(1)), null);
  assert.equal(display.accept(msg(2, { revision: 0 })), null);
  assert.equal(display.accept(msg(2, { type: "HEARTBEAT" })), "heartbeat");
  display.resynchronize();
  assert.equal(display.accept(msg(3, { type: "HEARTBEAT" })), null);
  assert.ok(display.accept(msg(4)));
  assert.equal(
    display.accept(msg(5, { type: "CLEAR", transaction: second })),
    null,
  );
  assert.equal(display.accept(msg(5, { type: "CLEAR" })), "clear");
  assert.ok(display.accept(msg(6, { transaction: second, revision: 2 })));
  assert.equal(display.accept(msg(7, { revision: 3 })), null);
});

test("freshness uses elapsed monotonic time", () => {
  assert.equal(displayFreshness(6_999, 1_000), "connected");
  assert.equal(displayFreshness(7_000, 1_000), "stale");
  assert.equal(displayFreshness(16_000, 1_000), "disconnected");
});
