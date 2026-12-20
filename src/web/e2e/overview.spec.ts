import { expect, test, type Page } from "@playwright/test";

// A journey's overview, from the Menu inside it and from its row in the Library.

const unique = () => `x${Date.now().toString(36)}`;
const card = (page: Page) => page.locator('article.card[aria-hidden="false"]');

test("a journey's overview shows how it began, its shape, and facts, from the Menu and the Library", async ({
  page,
}) => {
  const name = `Maar ${unique()}`;
  await page.goto("/");
  await page.getByLabel("What are you curious about?").fill(name);
  const wikipedia = page.getByRole("checkbox", { name: /Use Wikipedia/ });
  if (!(await wikipedia.isChecked())) await wikipedia.check();
  await page.getByRole("button", { name: "Explore", exact: true }).click();
  await expect(card(page).getByRole("status")).toHaveText("Reading");

  await page.locator(".masthead").getByRole("button", { name: "Menu" }).click();
  await page
    .getByRole("button", { name: "Journey overview", exact: true })
    .click();
  const overview = page.getByRole("dialog", { name });
  await expect(overview).toContainText("Started here on");
  await expect(overview.locator(".overview-setup")).toContainText("Wikipedia");
  await expect(overview.getByRole("img", { name: /^Its shape/ })).toBeVisible();
  await expect(overview).toContainText("What it was written from");
  await expect(overview).toContainText(/of its \d+ topics are explored/);
  // The owner sees the cost; the scripted model has no price set.
  await expect(overview).toContainText("What it has cost");
  await overview.getByRole("button", { name: "Close dialog" }).click();
  await expect(overview).toHaveCount(0);

  await page.goto("/journeys");
  await page.getByRole("button", { name: `Overview of ${name}` }).click();
  await expect(page.getByRole("dialog", { name })).toContainText(
    "Started here on",
  );
});

test("Overview opens from the Library and Menu using the local time zone", async ({
  page,
}) => {
  await page.goto("/journeys");
  const response = page.waitForResponse((r) =>
    r.url().includes("/api/me/overview?"),
  );
  await page.getByRole("button", { name: "Overview", exact: true }).click();
  const result = await response;
  expect(new URL(result.url()).searchParams.get("timeZone")).toBe(
    await page.evaluate(() => Intl.DateTimeFormat().resolvedOptions().timeZone),
  );
  const dialog = page.getByRole("dialog", { name: "Overview" });
  await expect(
    dialog.getByRole("img", { name: /^Your spending/ }),
  ).toBeVisible();
  await page.keyboard.press("Escape");
  await expect(dialog).toHaveCount(0);
  await page.locator(".masthead").getByRole("button", { name: "Menu" }).click();
  await page
    .locator(".masthead")
    .getByRole("button", { name: "Overview", exact: true })
    .click();
  await expect(dialog).toContainText("Your requests");
});

test("ranks whole journeys separately from your spending", async ({ page }) => {
  const cost = (amount: number) => ({
    cost: amount,
    calls: amount,
    inputTokens: 0,
    outputTokens: 0,
    unpriced: 0,
  });
  await page.route("**/api/me/overview?*", (route) =>
    route.fulfill({
      json: {
        timeZone: "America/New_York",
        journeys: [1, 2, 3, 4, 5, 6, 7].map((n) => ({
          id: String(n),
          name: `Trip ${n}`,
          subject: n === 1 ? null : "EverydayLife",
          sources: [],
          began: "import",
          startedAt: "2026-02-01T01:00:00Z",
          archivedAt: n === 7 ? "2026-03-01" : null,
          explored: 1,
          cost: cost(n),
          yourCost: cost(n === 7 ? 1 : n),
          lastReadAt: null,
        })),
        shared: [
          {
            id: "s",
            name: "Basalt",
            owner: { name: "Ana" },
            yourCost: cost(9),
            lastReadAt: null,
          },
        ],
        spending: {
          total: cost(36),
          thisMonth: cost(0),
          deletedJourneys: cost(3),
          noJourney: cost(2),
          models: [],
          kinds: [],
          months: Array.from({ length: 12 }, (_, i) => ({
            month: `2026-${String(i + 1).padStart(2, "0")}`,
            cost: cost(i === 0 ? 36 : 0),
          })),
        },
        totals: {
          journeys: 7,
          archived: 1,
          explored: 7,
          sharedWithYou: 1,
          daysReadOn: 0,
        },
        readDays: [],
      },
    }),
  );
  await page.setViewportSize({ width: 375, height: 812 });
  await page.goto("/journeys");
  await page.getByRole("button", { name: "Overview", exact: true }).click();
  const dialog = page.getByRole("dialog", { name: "Overview" });
  const ranking = dialog
    .getByRole("table", { name: /Everyone/ })
    .getByRole("row");
  await expect(ranking).toHaveCount(6);
  await expect(ranking.first()).toContainText("Trip 7 (archived)");
  await expect(ranking.first()).toContainText("$7.00 · You: $1.00");
  await expect(ranking.last()).toContainText("Other journeys (2)");
  await expect(ranking.last()).toContainText("$3.00");
  await expect(dialog).toContainText("Everyday life");
  await expect(dialog).toContainText("No subject yet");
  await expect(
    dialog.getByRole("img", { name: /Jan 2026 7 total, 7 imported/ }),
  ).toBeVisible();
  await expect(dialog).toContainText("Basalt · Ana");
  await expect(dialog).toContainText("Not read yet");
  await expect(dialog).toContainText("deleted or inaccessible");
  await expect(dialog).toContainText("without a journey");
  await dialog.getByText("Monthly figures").first().click();
  await expect(
    dialog.getByRole("table", { name: "When journeys began" }),
  ).toContainText("7 total, 7 imported");
  expect(await dialog.evaluate((d) => d.scrollWidth <= d.clientWidth)).toBe(
    true,
  );
});
