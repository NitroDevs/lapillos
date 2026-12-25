import { readFile } from "node:fs/promises";
import { expect, test, type Page } from "@playwright/test";

// The backup an admin downloads from the running app. With no sign-in, the one owner is the admin.

async function openBackup(page: Page) {
  await page.goto("/");
  await page.locator(".masthead").getByRole("button", { name: "Menu" }).click();
  await page
    .getByRole("button", { name: "Database backup", exact: true })
    .click();
  return page.getByRole("dialog", { name: "Database backup" });
}

test("an admin downloads a backup of the whole database, told it holds private journeys", async ({
  page,
}) => {
  const backup = await openBackup(page);
  await expect(backup.getByText(/private ones too/)).toBeVisible();

  const downloading = page.waitForEvent("download");
  await backup
    .getByRole("button", { name: "Download database backup" })
    .click();
  const download = await downloading;

  expect(download.suggestedFilename()).toMatch(
    /^lapillos-e2e-\d+-v\d+-\d{8}-\d{6}Z\.tar$/,
  );
  const file = await readFile(await download.path());
  // The database is the first file in it.
  expect(file.subarray(0, 14).toString()).toBe("lapillos.db.gz");
  await expect(backup.getByRole("status")).toContainText(
    download.suggestedFilename(),
  );
});

test("a backup that can't be made says why in the dialog", async ({ page }) => {
  const message =
    "Lapillos couldn't make a backup. A backup needs free disk space about the size of the database: check the disk, then try again. The server's log says why.";
  await page.route("**/api/admin/database/backup", (route) =>
    route.fulfill({
      status: 500,
      json: { code: "backupFailed", message },
    }),
  );
  const backup = await openBackup(page);

  await backup
    .getByRole("button", { name: "Download database backup" })
    .click();

  await expect(backup.getByRole("alert")).toHaveText(message);
  await expect(
    backup.getByRole("button", { name: "Download database backup" }),
  ).toBeEnabled();
});

test("a backup is checked, put back, and undone, all in the app", async ({
  page,
}) => {
  const id = Date.now().toString(36);
  const add = (concept: string) =>
    page.request.post("/api/journeys", {
      data: { concept },
      headers: { "X-Requested-With": "XMLHttpRequest" },
    });
  const names = async () => (await page.request.get("/api/journeys")).text();
  await add(`Before ${id}`);
  const made = await page.request.get("/api/admin/database/backup");
  await add(`After ${id}`);

  let backup = await openBackup(page);
  await backup.getByLabel("Backup to put back").setInputFiles({
    name: "notes.tar",
    mimeType: "application/x-tar",
    buffer: Buffer.from("Not a backup"),
  });
  await expect(backup.getByRole("alert")).toContainText(
    "isn't a whole Lapillos backup",
  );

  await backup.getByLabel("Backup to put back").setInputFiles({
    name: "lapillos.tar",
    mimeType: "application/x-tar",
    buffer: await made.body(),
  });
  const replace = backup.getByRole("button", {
    name: "Put this backup back",
  });
  await expect(replace).toBeVisible();
  await expect(backup.getByText(/It holds \d+ journeys?/)).toBeVisible();
  for (const [width, height] of [
    [1280, 720],
    [375, 760],
  ]) {
    await page.setViewportSize({ width, height });
    await replace.scrollIntoViewIfNeeded();
    expect(await backup.evaluate((d) => d.scrollWidth - d.clientWidth)).toBe(0);
    await page.screenshot({
      path: test.info().outputPath(`restore-${width}.png`),
    });
  }
  expect(await names()).toContain(`After ${id}`);

  await replace.click();
  await backup
    .getByRole("button", { name: "Open Lapillos" })
    .click({ timeout: 60_000 });
  await expect(page.locator(".masthead")).toBeVisible();
  expect(await names()).toContain(`Before ${id}`);
  expect(await names()).not.toContain(`After ${id}`);

  // The database it replaced is kept, and goes back the same way.
  backup = await openBackup(page);
  await backup.getByRole("button", { name: "Put it back…" }).first().click();
  await replace.click();
  await expect(
    backup.getByRole("button", { name: "Open Lapillos" }),
  ).toBeVisible({ timeout: 60_000 });
  expect(await names()).toContain(`After ${id}`);
});
