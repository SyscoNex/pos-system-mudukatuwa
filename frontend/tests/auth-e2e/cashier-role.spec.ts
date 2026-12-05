import { expect, test, type Page } from "@playwright/test";
import { randomUUID } from "node:crypto";
import { readFileSync } from "node:fs";

test.use({ trace: "off" });

async function signIn(page: Page, email: string, password: string) {
  await page.goto("/login");
  await page.getByLabel("Email address").fill(email);
  await page.getByLabel("Password", { exact: true }).fill(password);
  await page.getByRole("button", { name: "Sign in", exact: true }).click();
}

test("administrator adds a Cashier who can check out and pair the customer display", async ({
  page,
  browser,
}) => {
  test.skip(
    process.env.CONEX360_CASHIER_MYSQL_APPROVED !== "1",
    "Requires the approved local review database and synthetic fixture.",
  );
  test.setTimeout(90_000);
  page.setDefaultTimeout(12_000);
  const fixture = JSON.parse(
    readFileSync("../artifacts/auth-review/browser-fixture.json", "utf8"),
  ) as { email: string; password: string; businessName: string };
  expect(fixture.email).toMatch(/@example\.invalid$/);
  await signIn(page, fixture.email, fixture.password);
  await expect(page).toHaveURL(/select-business/);
  await page
    .getByRole("button", { name: new RegExp(fixture.businessName) })
    .first()
    .click();
  await expect(page).toHaveURL(/\/app$/);

  const suffix = randomUUID().slice(0, 8);
  const outletName = "Cashier test " + suffix;
  const itemName = "Cashier checkout sample " + suffix;
  const reason = "Synthetic Cashier acceptance test";
  async function post<T>(path: string, data: object = {}): Promise<T> {
    const session = await (
      await page.request.get("/api/v1/auth/session")
    ).json();
    const csrf = await (await page.request.get("/api/v1/auth/csrf")).json();
    const response = await page.request.post(path, {
      headers: {
        "X-Conex360-Context": session.contextVersion,
        "X-CSRF-TOKEN": csrf.token,
      },
      data,
    });
    expect(response.ok(), path + " returned " + response.status()).toBe(true);
    return response.status() === 204 ? (undefined as T) : response.json();
  }
  async function get<T>(path: string): Promise<T> {
    const session = await (
      await page.request.get("/api/v1/auth/session")
    ).json();
    const response = await page.request.get(path, {
      headers: { "X-Conex360-Context": session.contextVersion },
    });
    expect(response.ok(), path + " returned " + response.status()).toBe(true);
    return response.json();
  }
  const outlet = await post<{ id: string }>("/api/v1/organization/outlets", {
    name: outletName,
    code: "CASH-" + suffix,
    isActive: true,
    expectedVersion: "0",
    reason,
  });
  const [warehouse] = await get<{ id: string; version: string }[]>(
    "/api/v1/organization/warehouses?branchId=" + outlet.id,
  );
  await post("/api/v1/catalog/units/defaults");
  const units = await get<{ id: string; code: string }[]>(
    "/api/v1/catalog/units",
  );
  const unit = units.find((u) => u.code === "EA")!.id;
  const item = await post<{
    product: { id: string; version: string };
    units: { id: string; version: string }[];
  }>("/api/v1/catalog/products", {
    sku: "CASH-" + suffix,
    name: itemName,
    baseUnitId: unit,
    kind: "FINISHED",
    purchaseEnabled: true,
    saleEnabled: true,
    trackingMode: "NONE",
    isActive: true,
    expectedVersion: "0",
    reason,
    units: [
      {
        unitId: unit,
        toBaseFactor: "1",
        purchasePrice: "3",
        sellingPrice: "10",
        isPurchaseDefault: true,
        isSaleDefault: true,
        isActive: true,
        expectedVersion: "0",
        barcodes: [{ value: suffix, isActive: true, expectedVersion: "0" }],
      },
    ],
  });
  await post("/api/v1/inventory/opening-stock", {
    operationId: randomUUID(),
    warehouseId: warehouse!.id,
    warehouseVersion: warehouse!.version,
    expectedCurrency: "LKR",
    businessDate: new Date().toLocaleDateString("sv-SE", {
      timeZone: "Asia/Colombo",
    }),
    notes: reason,
    lines: [
      {
        itemId: item.product.id,
        itemVersion: item.product.version,
        itemUnitId: item.units[0]!.id,
        unitVersion: item.units[0]!.version,
        quantity: "2",
        enteredUnitCost: "3",
        condition: "AVAILABLE",
      },
    ],
  });

  await page.getByRole("link", { name: "Users & access" }).click();
  await page.getByRole("button", { name: "Add Staff" }).click();
  const form = page.getByRole("dialog");
  const email = "cashier-" + suffix + "@example.invalid";
  await form.getByLabel("Display name").fill("Synthetic Cashier " + suffix);
  await form.getByLabel("Email address").fill(email);
  await form
    .getByRole("combobox", { name: "Role", exact: true })
    .selectOption("CASHIER");
  await form.getByLabel(outletName, { exact: true }).check();
  await form.getByLabel("Reason").fill(reason);
  await form.getByRole("button", { name: "Create", exact: true }).click();
  const handoff = page.getByRole("dialog", { name: "Staff account created" });
  const temporary = handoff.getByLabel("Temporary password");
  await expect(temporary).not.toBeEmpty();
  const password = await temporary.inputValue();
  await handoff
    .getByRole("button", { name: "I have handed it over securely" })
    .click();
  const row = page.getByRole("row").filter({ hasText: email });
  await expect(
    row.getByRole("cell", { name: "Cashier", exact: true }),
  ).toBeVisible();

  const cashierContext = await browser.newContext({
    baseURL: new URL(page.url()).origin,
  });
  try {
    const cashier = await cashierContext.newPage();
    cashier.setDefaultTimeout(12_000);
    await signIn(cashier, email, password);
    await expect(cashier).toHaveURL(/\/account\/password$/);
    await cashier.getByLabel("Current or temporary password").fill(password);
    const changedPassword = randomUUID() + "!aA9";
    await cashier
      .getByLabel("New password", { exact: true })
      .fill(changedPassword);
    await cashier.getByLabel("Confirm new password").fill(changedPassword);
    await cashier.getByRole("button", { name: "Update password" }).click();
    await expect(cashier).toHaveURL(/\/pos$/);
    await expect(
      cashier.getByLabel("Selling warehouse").locator("option"),
    ).toHaveText(["Select warehouse", outletName + " · Main warehouse"]);
    await expect(
      cashier.getByLabel("Working outlet").locator("option:checked"),
    ).toHaveText(outletName);

    const session = await (
      await cashier.request.get("/api/v1/auth/session")
    ).json();
    const headers = { "X-Conex360-Context": session.contextVersion };
    for (const path of [
      "/organization/users",
      "/inventory/stock",
      "/pos/sales",
      "/catalog/suppliers",
    ]) {
      expect(
        (await cashier.request.get("/api/v1" + path, { headers })).status(),
        path,
      ).toBe(403);
    }
    await cashier.goto("/settings/users");
    await expect(cashier).toHaveURL(/\/pos$/);
    await expect(
      cashier.getByRole("link", { name: "Sales history" }),
    ).toHaveCount(0);
    const popup = cashier.waitForEvent("popup");
    await cashier
      .getByRole("button", { name: "Open Customer Display" })
      .click();
    const display = await popup;
    await expect(
      display.getByRole("heading", { name: "Welcome" }),
    ).toBeVisible();
    const scan = cashier.getByLabel("Search products or scan barcode");
    await scan.fill(suffix);
    await scan.press("Enter");
    await expect(display.getByText(itemName, { exact: true })).toBeVisible();
    await cashier.getByRole("button", { name: "Review checkout" }).click();
    await expect(
      display.getByRole("heading", { name: "Checkout total confirmed" }),
    ).toBeVisible();
    await cashier.getByLabel("Tendered cash").fill("10");
    cashier.once("dialog", (dialog) => void dialog.accept());
    await cashier.getByRole("button", { name: "Confirm sale" }).click();
    await expect(
      cashier.getByRole("heading", { name: "Sale recorded" }),
    ).toBeVisible();
    await expect(
      display.getByRole("heading", { name: "Thank you" }),
    ).toBeVisible();

    await row.getByRole("button", { name: "Edit", exact: true }).click();
    await form
      .getByRole("combobox", { name: "Role", exact: true })
      .selectOption("STAFF");
    await form.getByLabel("Reason").fill(reason);
    await form.getByLabel(/I confirm this change/).check();
    await form.getByRole("button", { name: "Save changes" }).click();
    await expect(
      row.getByRole("cell", { name: "Staff", exact: true }),
    ).toBeVisible();
  } finally {
    await cashierContext.close();
  }
});
