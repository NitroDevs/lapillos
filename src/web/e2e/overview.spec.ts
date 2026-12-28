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
  await page.locator(".source-picker summary").click();
  const wikipedia = page.getByRole("checkbox", { name: /Use Wikipedia/ });
  if (!(await wikipedia.isChecked())) await wikipedia.check();
  await page.getByRole("button", { name: "Explore", exact: true }).click();
  await expect(card(page).getByRole("status")).toHaveText("Reading");

  await page
    .locator(".masthead")
    .getByRole("button", { name: "Journey", exact: true })
    .click();
  await page
    .getByRole("link", { name: "Journey overview", exact: true })
    .click();
  await expect(page).toHaveURL(/\/journeys\/[\w-]+\/overview$/);
  const overview = page.getByRole("main");
  await expect(overview.getByRole("heading", { level: 1 })).toHaveText(name);
  await expect(page).toHaveTitle(`Overview of ${name} · Lapillos`);
  await expect(overview).toContainText("Started here on");
  await expect(overview.locator(".overview-setup")).toContainText("Wikipedia");
  await expect(overview.getByRole("img", { name: /^Its shape/ })).toBeVisible();
  await expect(overview).toContainText("What it was written from");
  await expect(overview).toContainText(/Topics explored\s*1 of \d+/);
  // The owner sees the cost; the scripted model has no price set.
  await expect(overview).toContainText("What it has cost");

  // It is a page: it can be loaded again, and leads back to the journey.
  await page.reload();
  await expect(overview).toContainText("Started here on");
  await overview.getByRole("link", { name: "Open journey" }).click();
  await expect(card(page).getByRole("status")).toHaveText("Reading");
  await page.goBack();
  await expect(overview).toContainText("Started here on");

  await page.goto("/journeys");
  await page.getByRole("link", { name: `Overview of ${name}` }).click();
  await expect(overview).toContainText("Started here on");
  await page.goBack();
  await expect(page).toHaveURL("/journeys");
});

/** The overview of a made-up journey, large enough to say all that one can. */
const large = () => {
  const day = (ago: number) =>
    new Date(Date.now() - ago * 864e5).toISOString().slice(0, 10);
  const cost = (dollars: number) => ({
    calls: 1,
    unpriced: 0,
    inputTokens: 1000,
    cachedTokens: 0,
    outputTokens: 1000,
    cost: dollars,
  });
  const concepts = Array.from({ length: 121 }, (_, i) => ({
    id: `c${i}`,
    name: i === 0 ? "Tephra" : `A layer of ash, number ${i}`,
    parent: i === 0 ? null : `c${Math.floor((i - 1) / 4)}`,
    depth: Math.ceil(Math.log(3 * i + 4) / Math.log(4)) - 1,
    origin: "Related",
    explored: i < 30 ? i + 1 : null,
    exploredAt: null,
    read: i < 20,
    visits: i < 20 ? 20 - i : 0,
    highlights: i === 3 ? 5 : 0,
    questions: 0,
  }));
  const topic = (i: number) => ({ id: `c${i}`, name: concepts[i].name });
  return {
    timeZone: "UTC",
    setup: {
      goal: null,
      sources: ["wikipedia", "websites"],
      startedAt: new Date(Date.now() - 80 * 864e5).toISOString(),
      models: [],
      writers: { app: true, people: [], agents: [] },
      began: { way: "home", from: "name" },
    },
    facts: {
      lastReadAt: new Date().toISOString(),
      daysReadOn: 4,
      explored: 30,
      onMap: 121,
      deepest: { topic: topic(29), depth: 3 },
      mostRelated: { topic: topic(1), count: 4 },
      crossLinks: 1,
      bridges: 1,
      journeysStarted: 0,
      words: 8729,
      passages: 240,
      highlights: 5,
      questions: 0,
      chats: 0,
      mostRead: { topic: topic(0), count: 20 },
      readLongestAgo: null,
    },
    shape: {
      concepts,
      crossLinks: [{ from: "c6", to: "c18" }],
      bridges: [{ from: "c9", to: "c25" }],
    },
    readDays: [70, 41, 6, 0].map((ago, i) => ({
      day: day(ago),
      visits: i + 1,
    })),
    writtenFrom: {
      sources: [
        { sourceId: "wikipedia", passages: 180 },
        { sourceId: "websites", passages: 60 },
      ],
      modelAlone: 3,
      sections: 38,
    },
    costs: {
      total: cost(0.6),
      kinds: [{ kind: "Explore", cost: cost(0.6) }],
      days: [
        { day: day(70), cost: cost(0.4) },
        { day: day(6), cost: cost(0.2) },
      ],
    },
  };
};

test("each picture of a journey's overview enlarges, and says as a table what it shows", async ({
  page,
}) => {
  await page.route("**/api/journeys/tephra/overview?*", (route) =>
    route.fulfill({ json: large() }),
  );
  await page.setViewportSize({ width: 1280, height: 1750 });
  await page.goto("/journeys/tephra/overview");
  const facts = page.getByRole("region", { name: "What it has become" });
  await expect(facts).toContainText("Topics explored30 of 121");
  // A topic's name stays within its sentence, and leads to the topic.
  const deepest = facts.getByRole("listitem").first();
  await expect(deepest).toHaveText(
    "Its deepest branch goes 3 steps out, to A layer of ash, number 29.",
  );
  await expect(deepest).toHaveCSS("display", "list-item");
  await expect(deepest.getByRole("link")).toHaveAttribute(
    "href",
    "/journeys/tephra?concept=c29",
  );
  await page.screenshot({ path: test.info().outputPath("overview.png") });
  await page.setViewportSize({ width: 1280, height: 900 });

  for (const [title, row] of [
    ["Its shape", "A layer of ash, number 2 1 Read by you"],
    ["Where your attention went", "A layer of ash, number 1 19 0 0"],
    ["When you read it", /, \d{4} 4$/],
    ["What it was written from", "Wikipedia 180 75%"],
    ["What it has cost", /\$0\.2000 \$0\.6000$/],
  ] as const) {
    const enlarge = page.getByRole("button", { name: `Enlarge “${title}”` });
    await enlarge.click();
    const dialog = page.getByRole("dialog", { name: title });
    await expect(dialog).toBeVisible();
    await page.screenshot({
      path: test.info().outputPath(`${title.replaceAll(" ", "-")}.png`),
    });
    const table = dialog.getByText("Show as a table");
    if (await table.isVisible()) await table.click();
    await expect(dialog.getByRole("row", { name: row })).toBeVisible();
    await page.keyboard.press("Escape");
    await expect(dialog).toHaveCount(0);
    await expect(enlarge).toBeFocused();
  }
});

test("a journey's overview fits a phone, and one that isn't there says so", async ({
  page,
}) => {
  await page.setViewportSize({ width: 375, height: 812 });
  const old = large();
  old.setup.startedAt = new Date(Date.now() - 400 * 864e5).toISOString();
  await page.route("**/api/journeys/tephra/overview?*", (route) =>
    route.fulfill({ json: old }),
  );
  await page.goto("/journeys/tephra/overview");
  await expect(page.getByRole("heading", { level: 1 })).toHaveText("Tephra");
  expect(
    await page
      .locator(".app-page")
      .evaluate((e) => e.scrollWidth - e.clientWidth),
  ).toBe(0);
  await page.screenshot({ path: test.info().outputPath("phone.png") });
  await page.getByRole("button", { name: "Enlarge “Its shape”" }).click();
  await expect(page.getByRole("dialog", { name: "Its shape" })).toBeVisible();
  // It starts at the middle of the tree, not at its edge.
  await expect(
    page.getByRole("dialog").locator("circle[data-tip^='Tephra:']"),
  ).toBeInViewport();
  await page.screenshot({ path: test.info().outputPath("phone-large.png") });
  await page.keyboard.press("Escape");

  // A year of reading scrolls rather than shrinking its words, and starts at the latest days.
  await page
    .getByRole("button", { name: "Enlarge “When you read it”" })
    .click();
  const year = page.getByRole("dialog", { name: "When you read it" });
  const month = await year.locator("svg text").first().boundingBox();
  expect(month!.height).toBeGreaterThan(10);
  await expect(year.locator("rect").last()).toBeInViewport();
  await page.screenshot({ path: test.info().outputPath("phone-year.png") });

  await page.goto("/journeys/00000000-0000-0000-0000-000000000000/overview");
  await expect(page.getByRole("alert")).toBeVisible();
  await expect(page.getByRole("link", { name: "Open journey" })).toHaveCount(0);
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
