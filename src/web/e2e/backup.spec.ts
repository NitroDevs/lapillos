import { readFile } from "node:fs/promises";
import { expect, test, type Page } from "@playwright/test";

// The backup an admin downloads from the running app. With no sign-in, the one owner is the admin.

async function openBackup(
  page: Page,
  from: "a fresh page" | "here" = "a fresh page",
) {
  if (from !== "here") await page.goto("/");
  await page.locator(".masthead").getByRole("button", { name: "Menu" }).click();
  await page
    .getByRole("link", { name: "Database backup", exact: true })
    .click();
  await expect(page).toHaveURL("/backup");
  return page.getByRole("main");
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

test("a backup that can't be made says why on the page", async ({ page }) => {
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

const preview = {
  id: "01a27121-0000-7000-8000-000000000001",
  version: 36,
  journeys: 3,
  people: 1,
  lastChanged: null,
  files: 0,
  filesMissing: 0,
  staysAdmin: true,
  signsOut: false,
};

/** Has the server take any file as a good backup, without a real one being put back. */
async function chooseBackup(
  page: Page,
  from: "a fresh page" | "here" = "a fresh page",
) {
  await page.route("**/api/admin/database/restore", (route) =>
    route.fulfill({
      json: route.request().method() === "POST" ? preview : [],
    }),
  );
  const backup = await openBackup(page, from);
  await backup.getByLabel("Backup to put back").setInputFiles({
    name: "lapillos.tar",
    mimeType: "application/x-tar",
    buffer: Buffer.from("A backup"),
  });
  await expect(backup.getByText(/It holds 3 journeys/)).toBeVisible();
  // With no sign-in, nobody has to sign in again.
  await expect(backup.getByText(/sign in again/)).toHaveCount(0);
  return backup;
}

test("a backup not wanted after all is dropped from the server", async ({
  page,
}) => {
  const dropped: string[] = [];
  await page.route(`**/api/admin/database/restore/${preview.id}`, (route) => {
    dropped.push(route.request().method());
    return route.fulfill({ status: 204 });
  });
  const backup = await chooseBackup(page);
  await backup.getByRole("button", { name: "Cancel" }).click();
  await expect(
    backup.getByRole("button", { name: "Choose a backup…" }),
  ).toBeVisible();
  await expect.poll(() => dropped).toEqual(["DELETE"]);

  // Leaving the page drops it too.
  await chooseBackup(page);
  await page.goBack();
  await expect.poll(() => dropped).toEqual(["DELETE", "DELETE"]);
});

test("when the server doesn't say how a restore went, the old page can't be used", async ({
  page,
}) => {
  await page.clock.install();
  let restored: { id: string; done: boolean } | undefined;
  await page.route(`**/api/admin/database/restore/${preview.id}`, (route) =>
    route.abort(),
  );
  await page.route("**/api/database", async (route) => {
    const answer = await route.fetch();
    return route.fulfill({ json: { ...(await answer.json()), restored } });
  });
  let backup = await chooseBackup(page);
  const replace = () =>
    backup.getByRole("button", { name: "Put this backup back" }).click();

  const leave = () => page.evaluate(() => history.back());
  const comeFromAnotherPage = () =>
    page.evaluate(() => {
      history.replaceState(null, "", "/journeys/another");
      history.pushState(null, "", "/");
    });

  // The answer to confirming is lost, and the backup is put back all the same.
  await comeFromAnotherPage();
  restored = { id: preview.id, done: true };
  await replace();
  await expect(async () => {
    await page.clock.runFor(1000);
    await expect(
      backup.getByRole("button", { name: "Open Lapillos" }),
    ).toBeVisible({ timeout: 500 });
  }).toPass();
  // Back would leave for a page that still shows the database replaced.
  await leave();
  await expect(page).toHaveURL("/");
  await expect(
    backup.getByRole("button", { name: "Open Lapillos" }),
  ).toBeVisible();

  // It never says.
  restored = undefined;
  backup = await chooseBackup(page);
  await comeFromAnotherPage();
  await replace();
  await expect(backup.getByText(/Putting the backup back/)).toBeVisible();
  await leave();
  await expect(page).toHaveURL("/");
  await expect(backup.getByText(/Putting the backup back/)).toBeVisible();
  // Some browsers close a dialog on a second Escape without asking.
  await page
    .getByRole("dialog")
    .evaluate((dialog: HTMLDialogElement) => dialog.close());
  await expect(backup.getByText(/Putting the backup back/)).toBeVisible();
  await expect(async () => {
    await page.clock.fastForward(130_000);
    await expect(
      backup.getByRole("button", { name: "Load the page again" }),
    ).toBeVisible({ timeout: 500 });
  }).toPass();
  await page.keyboard.press("Escape");
  await expect(page.getByRole("dialog")).toBeVisible();
  await expect(
    page.getByRole("dialog").getByRole("button", { name: /close/i }),
  ).toHaveCount(0);
});

test("an import that finishes late doesn't take away the page putting a backup back", async ({
  page,
}) => {
  let answer = () => {};
  const waiting = new Promise<void>((resolve) => (answer = resolve));
  await page.route("**/api/journeys/import", async (route) => {
    await waiting;
    await route.fulfill({ json: { id: "another", concepts: [] } });
  });
  await page.route(`**/api/admin/database/restore/${preview.id}`, (route) =>
    route.abort(),
  );
  await page.goto("/journeys");
  await page.getByLabel("Import journey").setInputFiles({
    name: "journey.json",
    mimeType: "application/json",
    buffer: Buffer.from("{}"),
  });
  const backup = await chooseBackup(page, "here");
  await backup.getByRole("button", { name: "Put this backup back" }).click();
  await expect(page.getByRole("dialog")).toBeVisible();
  const imported = page.waitForResponse("**/api/journeys/import");
  answer();
  await (await imported).finished();
  await page.waitForTimeout(500);
  await expect(page).toHaveURL("/backup");
  await expect(page.getByRole("dialog")).toBeVisible();
});

test("a journey that starts late doesn't take away the page putting a backup back", async ({
  page,
}) => {
  let answer = () => {};
  const waiting = new Promise<void>((resolve) => (answer = resolve));
  await page.route("**/api/journeys", async (route) => {
    if (route.request().method() === "POST") await waiting;
    await route.continue();
  });
  await page.route(`**/api/admin/database/restore/${preview.id}`, (route) =>
    route.abort(),
  );
  await page.goto("/");
  await page.getByLabel("What are you curious about?").fill("Ignimbrite");
  await page.getByRole("button", { name: "Explore", exact: true }).click();
  const backup = await chooseBackup(page, "here");
  await backup.getByRole("button", { name: "Put this backup back" }).click();
  await expect(page.getByRole("dialog")).toBeVisible();
  const started = page.waitForResponse(
    (r) => r.request().method() === "POST" && r.url().endsWith("/api/journeys"),
  );
  answer();
  await (await started).finished();
  await page.waitForTimeout(500);
  await expect(page).toHaveURL("/backup");
  await expect(page.getByRole("dialog")).toBeVisible();
});

test("someone who is no longer an admin is told so, and nothing has changed", async ({
  page,
}) => {
  await page.route(`**/api/admin/database/restore/${preview.id}`, (route) =>
    route.fulfill({
      status: 403,
      json: { code: "adminOnly", message: "Only an admin can do that." },
    }),
  );
  const backup = await chooseBackup(page);
  await backup.getByRole("button", { name: "Put this backup back" }).click();
  await expect(backup.getByRole("alert")).toHaveText(
    "Only an admin can do that.",
  );
  await expect(page.getByRole("dialog")).toHaveCount(0);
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
