import { expect, test } from "@playwright/test";

// The server under test always has a database it can use, so these answer for it as one holding an old database would.

const held = {
  state: "held",
  file: "lapillos.db",
  version: 0,
  supportedVersion: 8,
  problem: "unstamped",
  message:
    "The database lapillos.db was made by Lapillos before databases had a version, and this build reads only version 8.",
  size: 1_236_992,
  modifiedAt: "2026-12-13T04:52:54Z",
  replaced: null,
};

test("a migration mismatch explains how to keep using the database and offers the server details", async ({
  page,
}) => {
  const message =
    "Recorded 20261215000000_OtherBranch, expected 20261216012159_CreateJourneys.";
  await page.route("**/api/database", (route) =>
    route.fulfill({
      json: {
        ...held,
        version: 28,
        supportedVersion: 29,
        problem: "otherMigrations",
        message,
      },
    }),
  );
  await page.goto("/");
  await expect(page.getByText(/Try opening it with that build/)).toBeVisible();
  await page.getByText("Migration details").click();
  await expect(page.getByText(message)).toBeVisible();
  await expect(page.getByRole("link", { name: "Download" })).toBeVisible();
  await expect(page.getByRole("button", { name: "Keep it" })).toBeVisible();
  await expect(page.getByRole("button", { name: "Delete it" })).toBeVisible();
});

test("a database the server cannot use is explained, and can be kept or deleted from the app", async ({
  page,
}) => {
  const chosen: { url: string; confirm: string }[] = [];
  await page.route("**/api/database", (route) => route.fulfill({ json: held }));
  await page.route("**/api/database/*", async (route) => {
    chosen.push({
      url: new URL(route.request().url()).pathname,
      confirm: route.request().postDataJSON().confirm,
    });
    await route.fulfill({
      json: {
        ...held,
        state: "ready",
        version: 8,
        problem: null,
        replaced: {
          action: "renamed",
          version: 0,
          problem: "unstamped",
          renamedTo: "lapillos-v0-20261213-054634Z.db",
          at: "2026-12-13T05:46:34Z",
          atStartup: false,
        },
      },
    });
  });

  await page.goto("/journeys");
  await expect(
    page.getByRole("heading", { name: "Lapillos can't use its database" }),
  ).toBeVisible();
  await expect(
    page.getByText("from before databases had a version"),
  ).toBeVisible();
  await expect(page.getByText("1.2 MB")).toBeVisible();
  await expect(page.getByRole("link", { name: "Download" })).toHaveAttribute(
    "href",
    "/api/database/copy",
  );

  // Deleting asks again.
  await page.getByRole("button", { name: "Delete it" }).click();
  await expect(
    page.getByRole("button", { name: "Delete lapillos.db" }),
  ).toBeVisible();
  await page.getByRole("button", { name: "Cancel" }).click();
  expect(chosen).toEqual([]);

  await page.getByRole("button", { name: "Keep it" }).click();
  await expect(page.getByRole("status")).toContainText(
    "kept beside it as lapillos-v0-20261213-054634Z.db",
  );
  expect(chosen).toEqual([
    { url: "/api/database/rename", confirm: "lapillos.db" },
  ]);

  await page.unroute("**/api/database");
  await page.getByRole("button", { name: "Start exploring" }).click();
  await expect(page.getByLabel("What are you curious about?")).toBeVisible();
});

test("a failed upgrade says which step failed and why, and that waiting for a fixed build keeps everything", async ({
  page,
}) => {
  await page.route("**/api/database", (route) =>
    route.fulfill({
      json: {
        ...held,
        version: 28,
        supportedVersion: 29,
        problem: "upgradeFailed",
        message:
          "The database lapillos.db is version 28, and upgrading it to version 29 failed at the step from version 28 to 29: no such column: Why The database is as it was.",
        upgradeFailure: {
          step: 28,
          reason: "no such column: Why",
          at: "2026-12-16T05:10:00Z",
        },
      },
    }),
  );
  await page.goto("/journeys");
  await expect(
    page.getByRole("heading", { name: "Lapillos can't use its database" }),
  ).toBeVisible();
  await expect(
    page.getByText("a step of the upgrade failed. The database is as it was"),
  ).toBeVisible();
  await expect(page.getByText("Version 28 to 29, on")).toBeVisible();
  await expect(page.getByText("no such column: Why")).toBeVisible();
  await expect(
    page.getByText("Waiting for a fixed build keeps everything."),
  ).toBeVisible();
  await expect(page.getByRole("link", { name: "Download" })).toBeVisible();
  await expect(page.getByRole("button", { name: "Keep it" })).toBeVisible();
});

test("a request the server refuses for its database brings up the same page", async ({
  page,
}) => {
  // As when the server was started again with an older database while the app was open.
  await page.route("**/api/journeys**", (route) =>
    route.fulfill({
      status: 409,
      json: {
        code: "databaseVersionUnsupported",
        message: held.message,
        database: held,
      },
    }),
  );
  await page.goto("/journeys");
  await expect(
    page.getByRole("heading", { name: "Lapillos can't use its database" }),
  ).toBeVisible();
});
