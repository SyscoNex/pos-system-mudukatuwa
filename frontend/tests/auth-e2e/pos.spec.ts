import { test, expect } from "@playwright/test";
import { readFileSync } from "node:fs";
import path from "node:path";

test("cashier reports only committed payments to its own display and reprints the original sale", async ({
  page,
  context,
}) => {
  test.skip(
    process.env.CONEX360_POS_MYSQL_APPROVED !== "1",
    "Requires the approved P1-08 synthetic database.",
  );
  const evidence = path.resolve(
    process.env.CONEX360_POS_EVIDENCE ?? "../artifacts/auth-review",
  );
  const fixture = JSON.parse(
    readFileSync(path.join(evidence, "browser-fixture.json"), "utf8"),
  ) as {
    email: string;
    password: string;
    businessName: string;
  };
  await page.goto("/login");
  await page.getByLabel("Email address").fill(fixture.email);
  await page.getByLabel("Password", { exact: true }).fill(fixture.password);
  await page.getByRole("button", { name: "Sign in", exact: true }).click();
  await expect(page).toHaveURL(/select-business/);
  await page
    .getByRole("button", { name: new RegExp(fixture.businessName) })
    .first()
    .click();
  await expect(page).toHaveURL(/\/app$/);
  await page.goto("/pos");
  const warehouse = page.getByLabel("Selling warehouse");
  await warehouse.selectOption({
    label: "Synthetic POS Outlet · Main warehouse",
  });
  const popup = page.waitForEvent("popup");
  await page.getByRole("button", { name: "Open Customer Display" }).click();
  const display = await popup;
  await expect(
    display.getByText("Coconut Works", { exact: true }),
  ).toBeVisible();
  const scan = page.getByLabel("Search products or scan barcode");
  await scan.fill("000108001");
  await scan.press("Enter");
  await expect(display.getByText("Synthetic checkout oil")).toBeVisible();
  await expect(
    display.getByRole("heading", { name: "Cart in progress" }),
  ).toBeVisible();
  await page.getByRole("button", { name: "Review checkout" }).click();
  await expect(
    display.getByRole("heading", { name: "Checkout total confirmed" }),
  ).toBeVisible();
  await expect(
    display.getByText("LKR 100.01", { exact: true }).first(),
  ).toBeVisible();
  await display.reload();
  await expect(
    display.getByRole("heading", { name: "Checkout total confirmed" }),
  ).toBeVisible();
  const another = await context.newPage();
  await another.goto("/pos");
  await another
    .getByLabel("Selling warehouse")
    .selectOption({ label: "Synthetic POS Outlet · Main warehouse" });
  const otherPopup = another.waitForEvent("popup");
  await another.getByRole("button", { name: "Open Customer Display" }).click();
  const empty = await otherPopup;
  await expect(empty.getByText("Coconut Works", { exact: true })).toBeVisible();
  await expect(empty.getByText("Synthetic checkout oil")).toHaveCount(0);
  await page.screenshot({
    path: path.join(evidence, "p108-cashier.png"),
    fullPage: true,
  });
  page.on("dialog", (dialog) => void dialog.accept());
  await page.getByLabel("Tendered cash").fill("1");
  await page.getByRole("button", { name: "Confirm sale" }).click();
  await expect(
    display.getByRole("heading", { name: "Checkout requires attention" }),
  ).toBeVisible();
  await expect(display.getByText("Amount paid", { exact: false })).toHaveCount(
    0,
  );
  await page.getByLabel("Tendered cash").fill("120");
  await page.getByRole("button", { name: "Confirm sale" }).click();
  await expect(
    page.getByRole("heading", { name: "Sale recorded" }),
  ).toBeVisible();
  await expect(
    display.getByRole("heading", { name: "Thank you" }),
  ).toBeVisible();
  await expect(display.getByText("LKR 19.99", { exact: true })).toBeVisible();
  await display.screenshot({
    path: path.join(evidence, "p108-display.png"),
    fullPage: true,
  });
  await expect(empty.getByRole("heading", { name: "Welcome" })).toBeVisible();
  await expect(display.getByRole("heading", { name: "Welcome" })).toBeVisible({
    timeout: 10_000,
  });
  const sale = (await page
    .locator(".pos-receipt strong")
    .first()
    .textContent())!;
  await page.getByRole("link", { name: "Sales history" }).click();
  await page.getByLabel("Search sales by number").fill(sale);
  await page.getByRole("button", { name: new RegExp(sale) }).click();
  await page.evaluate(() => {
    window.print = () => {};
  });
  await page.getByRole("button", { name: "Reprint original receipt" }).click();
  await expect(
    page.locator(".pos-receipt").getByText(sale, { exact: true }),
  ).toBeVisible();
  await expect(
    page.getByRole("button", { name: new RegExp(sale) }),
  ).toHaveCount(1);
  await page.getByText("Post original-sale return", { exact: true }).click();
  await expect(
    page.getByPlaceholder("Return quantity in base units"),
  ).toBeVisible();
  await page.getByPlaceholder("Return quantity in base units").fill("1");
  await page
    .locator("form")
    .filter({
      has: page.getByRole("button", { name: "Post return", exact: true }),
    })
    .getByLabel("Reason")
    .fill("Synthetic return");
  await page.getByRole("button", { name: "Post return", exact: true }).click();
  await expect(page.getByText(/Credit awaiting refund/)).toBeVisible();
  await page
    .locator("summary")
    .filter({ hasText: /^Record refund$/ })
    .click();
  const refund = page.locator("form").filter({
    has: page.getByRole("button", { name: "Record refund", exact: true }),
  });
  await refund.getByLabel("Amount").fill("100.01");
  await refund.getByLabel("Reason").fill("Synthetic refund");
  await refund.getByRole("button", { name: "Record refund" }).click();
  await expect(page.getByText(/Refund · CASH · 100.01/)).toBeVisible();
  await page.setViewportSize({ width: 390, height: 844 });
  expect(
    await page.evaluate(
      () => document.documentElement.scrollWidth <= window.innerWidth,
    ),
  ).toBe(true);
});
