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
  await expect(backup.getByText("restore.tar")).toBeVisible();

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
