import { test, expect } from "@playwright/test";
import { readFileSync } from "node:fs";
import path from "node:path";

test("filter the dashboard and export an authorized sales report", async ({
  page,
}) => {
  test.skip(
    process.env.CONEX360_REPORTS_MYSQL !== "1",
    "Requires the isolated synthetic reporting fixture.",
  );
  const evidence = path.resolve("../artifacts/p108-clean");
  const fixture = JSON.parse(
    readFileSync(path.join(evidence, "browser-fixture.json"), "utf8"),
  ) as {
    email: string;
    password: string;
    businessName: string;
  };
  await page.goto(
    (process.env.CONEX360_REPORTS_ORIGIN ?? "http://127.0.0.1:3619") + "/login",
  );
  await page.getByLabel("Email address").fill(fixture.email);
  await page.getByLabel("Password", { exact: true }).fill(fixture.password);
  await page.getByRole("button", { name: "Sign in", exact: true }).click();
  await expect(page).toHaveURL(/select-business/);
  await page
    .getByRole("button", { name: new RegExp(fixture.businessName) })
    .first()
    .click();
  await expect(
    page.getByRole("heading", { name: "Dashboard", exact: true }),
  ).toBeVisible();
  await page
    .getByRole("combobox", { name: "Period", exact: true })
    .selectOption("today");
  await page
    .getByRole("combobox", { name: "Outlet", exact: true })
    .selectOption({ label: "Synthetic POS Outlet" });
  await page.getByRole("button", { name: "Apply filters" }).click();
  await expect(
    page.getByRole("heading", { name: "Period sales", exact: true }),
  ).toBeVisible();
  await expect(
    page
      .getByRole("table", { name: "Period sales", exact: true })
      .getByRole("row")
      .nth(1),
  ).toContainText(/LKR.*[1-9]/);
  await page.screenshot({
    path: path.join(evidence, "p109-dashboard.png"),
    fullPage: false,
  });
  await page
    .getByRole("link", { name: "Open Sales report", exact: true })
    .first()
    .click();
  await expect(page).toHaveURL(/reports\/sales/);
  const download = page.waitForEvent("download");
  await page
    .getByRole("button", { name: "Download Period sales CSV", exact: true })
    .click();
  const file = await download;
  expect(file.suggestedFilename()).toBe("conex360-sales.csv");
  const downloaded = await file.path();
  expect(readFileSync(downloaded, "utf8")).toContain('"Completed sales"');
  await page.screenshot({
    path: path.join(evidence, "p109-sales.png"),
    fullPage: false,
  });
  await page.setViewportSize({ width: 390, height: 844 });
  expect(
    await page.evaluate(
      () => document.documentElement.scrollWidth <= innerWidth,
    ),
  ).toBe(true);
});
