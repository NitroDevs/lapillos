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

  await page
    .locator(".masthead")
    .getByRole("button", { name: "Journey", exact: true })
    .click();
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

test("the Library's Overview looks like the button beside it", async ({
  page,
}) => {
  await page.goto("/journeys");
  const overview = page.getByRole("link", { name: "Overview", exact: true });
  const look = (e: Element) => {
    const { color, textDecorationLine, fontWeight, height } =
      getComputedStyle(e);
    return { color, textDecorationLine, fontWeight, height };
  };
  const beside = await page.locator(".library .import").evaluate(look);

  expect(beside.textDecorationLine).toBe("none");
  expect(await overview.evaluate(look)).toEqual(beside);
});

test("Overview opens from the Library and Menu using the local time zone", async ({
  page,
}) => {
  await page.goto("/journeys");
  const response = page.waitForResponse((r) =>
    r.url().includes("/api/me/overview?"),
  );
  await page.getByRole("link", { name: "Overview", exact: true }).click();
  const result = await response;
  expect(new URL(result.url()).searchParams.get("timeZone")).toBe(
    await page.evaluate(() => Intl.DateTimeFormat().resolvedOptions().timeZone),
  );
  const main = page.getByRole("main");
  await expect(main.getByRole("img", { name: /^Your spending/ })).toBeVisible();
  await page.goBack();
  await expect(page).toHaveURL("/journeys");
  await page.locator(".masthead").getByRole("button", { name: "Menu" }).click();
  await page
    .locator(".masthead")
    .getByRole("link", { name: "Overview", exact: true })
    .click();
  await expect(main).toContainText("Your requests");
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
  await page.getByRole("link", { name: "Overview", exact: true }).click();
  const main = page.getByRole("main");
  const ranking = main
    .getByRole("table", { name: /Everyone/ })
    .getByRole("row");
  await expect(ranking).toHaveCount(6);
  await expect(ranking.first()).toContainText("Trip 7 (archived)");
  await expect(ranking.first()).toContainText("$7.00 · You: $1.00");
  await expect(ranking.last()).toContainText("Other journeys (2)");
  await expect(ranking.last()).toContainText("$3.00");
  await expect(main).toContainText("Everyday life");
  await expect(main).toContainText("No subject yet");
  await expect(
    main.getByRole("img", { name: /Jan 2026 7 total, 7 imported/ }),
  ).toBeVisible();
  await expect(main).toContainText("Basalt · Ana");
  await expect(main).toContainText("Not read yet");
  await expect(main).toContainText("deleted or inaccessible");
  await expect(main).toContainText("without a journey");
  await main.getByText("Monthly figures").first().click();
  await expect(
    main.getByRole("table", { name: "When journeys began" }),
  ).toContainText("7 total, 7 imported");
  expect(await main.evaluate((d) => d.scrollWidth <= d.clientWidth)).toBe(true);
});
