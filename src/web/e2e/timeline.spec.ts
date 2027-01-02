import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Page } from "@playwright/test";
import { callTool } from "./callTool";
import { turnTo } from "./card";

// The Timeline shows a journey's dated Events. The scripted model writes the journey, and a copy of its file is given
// Concepts, Events and Eras, as an agent would over MCP.

const card = (page: Page) => page.locator('article.card[aria-hidden="false"]');
const stone = (page: Page, name: string) =>
  page
    .locator('button.pebble:not([aria-hidden="true"])')
    .filter({ has: page.getByText(name, { exact: true }) });
const view = (page: Page) => page.getByRole("region", { name: "Timeline" });
const timelineButton = (page: Page) =>
  page.getByRole("button", { name: "Timeline", exact: true });
const mapButton = (page: Page) =>
  page.getByRole("button", { name: "Map", exact: true });
/** An Event in the list, which is all of them. */
const event = (page: Page, name: string) =>
  view(page).getByRole("button", { name: new RegExp(`^${name}`) });

/** The one topic of each journey here that nobody has explored. */
const UNEXPLORED = "A topic to explore";
/** Gives Events to the journey's start, which has a name of its own. */
const START = "The start";

interface Dated {
  name: string;
  date: string;
  quote?: string;
}

/** Makes a journey of a start and some Concepts on one branch, each with its Events. Answers its id. */
async function makeJourney(
  page: Page,
  concepts: Record<string, Dated[]>,
  eras: { name: string; date: string }[] = [],
  /** Those that grew from another of them, and not from the start. */
  parents: Record<string, string> = {},
  /** The two ends of each Cross-link. */
  links: [string, string][] = [],
  useWikipedia = false,
) {
  await page.emulateMedia({ reducedMotion: "reduce" });
  await page.goto("/");
  if (useWikipedia) {
    await page.locator(".source-picker summary").click();
    await page.getByLabel(/^Use Wikipedia/).check();
  }
  await page
    .getByLabel("What are you curious about?")
    .fill(`Obsidian x${Date.now().toString(36)}`);
  await page.getByRole("button", { name: "Explore", exact: true }).click();
  await expect(card(page).getByRole("status")).toHaveText("Reading");
  // Its Related Topics come a moment after its text, and the file is to have them.
  await expect(
    card(page).getByRole("button", { name: "More topics" }),
  ).toBeEnabled();
  const id = /\/journeys\/([\w-]+)/.exec(page.url())![1];
  const file = await (
    await page.request.get(`/api/journeys/${id}/export`)
  ).json();
  const start = file.concepts.find((c: any) => c.parentId === null);
  const topic = file.concepts.find((c: any) => c.status === "Unexplored");
  const writtenAt = start.exploredAt;
  const dated = (events: Dated[] = []) =>
    events.map((e) => ({ writtenAt, ...e }));
  const names = Object.keys(concepts);
  const idOf = (name: string) => `made-${names.indexOf(name)}`;
  file.concepts = [
    { ...start, events: dated(concepts[START]) },
    { ...topic, name: UNEXPLORED, events: dated(concepts[UNEXPLORED]) },
    ...Object.entries(concepts)
      .filter(([name]) => name !== UNEXPLORED && name !== START)
      .map(([name, events], i) => ({
        ...start,
        id: idOf(name),
        name,
        parentId: parents[name] ? idOf(parents[name]) : start.id,
        side: i % 2 ? 1 : -1,
        origin: topic.origin,
        why: topic.why,
        suggestedAt: topic.suggestedAt,
        events: dated(events),
      })),
  ];
  file.eras = eras.map((e) => ({ ...e, writtenAt }));
  file.crossLinks = links.map(([from, to], i) => ({
    id: `l${i}`,
    from: idOf(from),
    to: idOf(to),
    label: "is traded for",
    reads: "",
    createdAt: writtenAt,
  }));
  const imported = await page.request.post("/api/journeys/import", {
    data: file,
  });
  expect(imported.ok(), await imported.text()).toBe(true);
  return (await imported.json()).id as string;
}

const CONCEPTS: Record<string, Dated[]> = {
  "First glass": [
    { name: "Glass is traded", date: "1201/1300" },
    { name: "A ship is lost", date: "1250~" },
  ],
  "Second glass": [
    { name: "A furnace opens", date: "1291-11-08" },
    { name: "A strike", date: "1295-03-01/1295-03-20" },
    { name: "A private recipe", date: "1297" },
  ],
  "Without a date": [],
};
const ERAS = [
  { name: "The early trade", date: "1201/1290" },
  { name: "The island", date: "1290/1300" },
];

test("the Timeline shows a journey's Events, and leads to each on the map", async ({
  page,
}) => {
  const id = await makeJourney(page, CONCEPTS, ERAS);
  await page.goto(`/journeys/${id}`);
  await expect(card(page)).toBeVisible();
  await timelineButton(page).click();
  await expect(
    view(page).getByRole("heading", { name: "5 Events" }),
  ).toBeVisible();
  await expect(timelineButton(page)).toBeFocused();
  // By Era, in the order of time.
  await expect(view(page).getByRole("heading", { level: 3 })).toHaveText([
    "The early trade1201 to 1290",
    "The island1290 to 1300",
  ]);
  await expect(event(page, "A ship is lost")).toHaveText(
    "A ship is lostabout 1250 (claim)",
  );
  await expect(view(page).locator(".mark")).toHaveCount(5);

  // From the ribbon. The list opens it, and says what it rests on.
  await view(page)
    .locator(".event-label", { hasText: "Glass is traded" })
    .click();
  await expect(event(page, "Glass is traded")).toBeFocused();
  await expect(event(page, "Glass is traded")).toHaveAttribute(
    "aria-expanded",
    "true",
  );
  await expect(view(page).getByText(/its writer’s claim/)).toBeVisible();

  // Read goes to the map, with the card open.
  await view(page).getByRole("button", { name: "Read" }).click();
  await expect(view(page)).toHaveCount(0);
  await expect(card(page).getByRole("heading", { level: 1 })).toHaveText(
    "First glass",
  );
  // From the card that is open already, Read gives its text the focus back.
  await timelineButton(page).click();
  await view(page).getByRole("button", { name: "Read" }).click();
  await expect(
    card(page).getByRole("tabpanel", { name: "Read" }),
  ).toBeFocused();
  // The Timeline opens at the Concept being read.
  await timelineButton(page).click();
  await expect(event(page, "Glass is traded")).toHaveAttribute(
    "aria-expanded",
    "true",
  );

  // Going back to the map points to the chosen Event's Concept, and opens nothing.
  await event(page, "A strike").click();
  await mapButton(page).click();
  await expect(view(page)).toHaveCount(0);
  await expect(card(page)).toHaveCount(0);
  await expect(stone(page, "Second glass")).toBeFocused();
  await expect(stone(page, "Second glass")).toBeInViewport();

  // A Concept without dates leads there too.
  await timelineButton(page).click();
  await view(page).getByText("Concepts without dates").click();
  await view(page).getByRole("button", { name: "Without a date" }).click();
  await expect(stone(page, "Without a date")).toBeFocused();
});

test("the keyboard reaches every Event, and the map comes back as it was", async ({
  page,
}) => {
  const id = await makeJourney(page, CONCEPTS, ERAS);
  await page.goto(`/journeys/${id}`);
  await expect(card(page)).toBeVisible();
  await page.keyboard.press("t");
  await expect(view(page)).toBeVisible();
  // Out and back changes nothing on the map: the card is still open.
  await page.keyboard.press("Escape");
  await expect(view(page)).toHaveCount(0);
  await expect(card(page)).toBeVisible();
  await page.keyboard.press("t");

  // The list is one stop, and the arrows go through it.
  await event(page, "Glass is traded").focus();
  await page.keyboard.press("ArrowDown");
  await expect(event(page, "A ship is lost")).toBeFocused();
  await expect(event(page, "A ship is lost")).toHaveAttribute(
    "aria-expanded",
    "true",
  );
  await page.keyboard.press("End");
  await expect(event(page, "A private recipe")).toBeFocused();
  await page.keyboard.press("ArrowDown");
  await expect(event(page, "A private recipe")).toBeFocused();
  await page.keyboard.press("Home");
  await expect(event(page, "Glass is traded")).toBeFocused();
  await page.keyboard.press("Tab");
  await expect(view(page).getByRole("button", { name: "Read" })).toBeFocused();

  // The map underneath is out of the way of the keyboard and of a screen reader.
  await expect(page.locator(".map")).toHaveAttribute("inert", "");
  const { violations } = await new AxeBuilder({ page })
    .withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa"])
    .analyze();
  expect(
    violations
      .filter((v) => v.impact === "serious" || v.impact === "critical")
      .map((v) => `${v.id}: ${v.nodes.map((n) => n.target.join(" ")).join()}`),
  ).toEqual([]);
});

/** The open card's list of its Concept's Events, in a tab of their own, and the way to one of them. */
const onCard = (page: Page) => page.locator(".card-events");
const cardEvent = (page: Page, name: string) =>
  onCard(page).getByRole("button", { name });
const eventsPanel = (page: Page) =>
  card(page).getByRole("tabpanel", { name: /^Events/ });
const eventsTab = (page: Page) =>
  card(page).getByRole("tab", { name: /^Events/ });

test("an open Concept lists its Events, and leads to each on the Timeline", async ({
  page,
}) => {
  const long = Array.from({ length: 8 }, (_, i) => ({
    name: `Firing ${i + 1}`,
    date: `${1700 + i * 20}`,
  }));
  const id = await makeJourney(page, {
    [START]: [
      { name: "Glass is found", date: "1100" },
      { name: "Glass is cut", date: "1754/1763" },
    ],
    "First glass": long.toReversed(),
    "Without a date": [],
  });
  await page.goto(`/journeys/${id}`);
  await expect(eventsTab(page)).toHaveText("Events2");
  await turnTo(card(page), "Events");
  await expect(onCard(page).getByRole("listitem")).toHaveText([
    "1100 Glass is found",
    "1754 to 1763 Glass is cut",
  ]);

  // From the start of the journey too, and not only to its first. The focus goes along, and comes back to the list.
  await cardEvent(page, "Glass is cut").click();
  await expect(event(page, "Glass is cut")).toBeFocused();
  await expect(event(page, "Glass is cut")).toHaveAttribute(
    "aria-expanded",
    "true",
  );
  await expect(
    view(page).locator('.mark[data-on][data-tip^="Glass is cut"]'),
  ).toBeInViewport();
  await page.keyboard.press("Escape");
  await expect(view(page)).toHaveCount(0);
  await expect(eventsPanel(page)).toBeFocused();
  // Opened again without choosing, it is as it was left.
  await page.keyboard.press("t");
  await expect(event(page, "Glass is cut")).toHaveAttribute(
    "aria-expanded",
    "true",
  );
  await expect(timelineButton(page)).toBeFocused();

  // One chosen on the card wins over where the Timeline was left.
  await page.keyboard.press("t");
  await expect(eventsPanel(page)).toBeFocused();
  await cardEvent(page, "Glass is found").focus();
  await page.keyboard.press("Enter");
  await expect(event(page, "Glass is found")).toBeFocused();
  await expect(event(page, "Glass is cut")).toHaveAttribute(
    "aria-expanded",
    "false",
  );

  // Another Event's Concept is where the way back leads, if one is chosen meanwhile.
  await event(page, "Firing 3").click();
  await page.keyboard.press("Escape");
  await expect(stone(page, "First glass")).toBeFocused();
  await expect(card(page)).toHaveCount(0);
  await page.keyboard.press("Enter");

  // All of them, in the order of time. Another Concept opens at its text.
  await expect(onCard(page)).toBeHidden();
  await turnTo(card(page), "Events");
  const names = onCard(page).locator("li b");
  await expect(names).toHaveText(long.map((e) => e.name));
  const { violations } = await new AxeBuilder({ page })
    .include(".card-events")
    .withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa"])
    .analyze();
  expect(violations.map((v) => v.id)).toEqual([]);
  await page.screenshot({ path: test.info().outputPath("card.png") });
  await cardEvent(page, "Firing 8").click();
  await expect(event(page, "Firing 8")).toBeFocused();
  // A stretched Timeline comes to it as well.
  const stretch = view(page).getByRole("button", { name: "Stretch time" });
  for (let i = 0; i < 4; i++) await stretch.click();
  await page.keyboard.press("t");
  await cardEvent(page, "Firing 1").click();
  await expect(
    view(page).locator('.mark[data-on][data-tip^="Firing 1"]'),
  ).toBeInViewport();
  await page.keyboard.press("t");
  await expect(eventsPanel(page)).toBeFocused();
  // Escape steps back to the text before the map.
  await page.keyboard.press("Escape");
  await expect(
    card(page).getByRole("tabpanel", { name: "Read" }),
  ).toBeFocused();

  await page.getByRole("button", { name: "Whole map", exact: true }).click();
  await stone(page, "Without a date").click();
  await expect(card(page).getByRole("heading", { level: 1 })).toHaveText(
    "Without a date",
  );
  await expect(eventsTab(page)).toHaveCount(0);
});

test("the open card keeps up with its Events", async ({ page, request }) => {
  // Each of three changes may wait for the page's next look, which is every 8 seconds.
  test.slow();
  const id = await makeJourney(page, { "First glass": [] });
  const { token } = await (
    await request.post("/api/me/agent-tokens", {
      data: { name: "Calendar", access: "write", days: 1 },
    })
  ).json();
  const date = async (events: Dated[]) => {
    await callTool(request, token, "set_timeline", {
      journeyId: id,
      model: "test",
      concepts: [{ conceptId, events }],
    });
    // It looks when the reader comes back to the tab, as well as every few seconds.
    await page.evaluate(() =>
      document.dispatchEvent(new Event("visibilitychange")),
    );
  };
  const journey = await (await request.get(`/api/journeys/${id}`)).json();
  const conceptId = journey.concepts.find((c: any) => c.parentId === null).id;
  await page.goto(`/journeys/${id}`);
  await expect(card(page)).toBeVisible();
  await expect(onCard(page)).toHaveCount(0);
  const lines = onCard(page).getByRole("listitem");
  const soon = { timeout: 20_000 };
  await date([{ name: "Glass is found", date: "1100" }]);
  await expect(eventsTab(page)).toBeVisible(soon);
  await turnTo(card(page), "Events");
  await expect(lines).toHaveText(["1100 Glass is found"]);
  await lines.getByRole("button").focus();
  await date([
    { name: "Glass is found", date: "1150" },
    { name: "Glass is cut", date: "1300" },
  ]);
  await expect(lines).toHaveText(
    ["1150 Glass is found", "1300 Glass is cut"],
    soon,
  );
  // The line that had the focus went with its old date, and the last ones take the tab along.
  await expect(eventsPanel(page)).toBeFocused();
  await lines.first().getByRole("button").focus();
  await date([]);
  await expect(eventsTab(page)).toHaveCount(0, soon);
  await expect(
    card(page).getByRole("tabpanel", { name: "Read" }),
  ).toBeFocused();
});

test("time stretches, and a very short Event has a close-up", async ({
  page,
}) => {
  const id = await makeJourney(page, CONCEPTS, ERAS);
  await page.goto(`/journeys/${id}`);
  await timelineButton(page).click();
  const closer = view(page).getByRole("button", { name: "Stretch time" });
  const wider = view(page).getByRole("button", { name: "Squeeze time" });
  const fit = view(page).getByRole("button", { name: "Fit" });
  await expect(fit).toHaveAttribute("aria-pressed", "true");
  await expect(wider).toBeDisabled();
  const ground = view(page).locator(".timeline-ground");
  const height = async () => (await ground.boundingBox())!.height;
  const whole = await height();
  await closer.click();
  await closer.click();
  expect(await height()).toBeGreaterThan(whole);
  await expect(fit).toHaveAttribute("aria-pressed", "false");

  // Nineteen days in a century are a dot, until close up.
  await event(page, "A strike").click();
  const strike = view(page).locator('.mark[data-tip^="A strike"]');
  await expect(strike.locator("[data-short]")).toHaveCount(1);
  await view(page).getByRole("button", { name: "Close up" }).click();
  await expect(strike.locator("[data-short]")).toHaveCount(0);
  await expect(strike).toBeInViewport();
  await expect(
    view(page).getByRole("button", { name: "Close up" }),
  ).toHaveCount(0);

  // Kept while the reader is at the map.
  await mapButton(page).click();
  await timelineButton(page).click();
  await expect(strike).toBeInViewport();
  await expect(fit).toHaveAttribute("aria-pressed", "false");
  // With none chosen, so is how far down the reader was.
  await event(page, "A strike").click();
  const ribbon = view(page).locator(".timeline-scroll");
  // The page hears of a scroll as the next frame is drawn, and keeps the place then.
  const down = await ribbon.evaluate(async (r) => {
    const heard = new Promise((done) =>
      r.addEventListener("scroll", done, { once: true }),
    );
    r.scrollTo(0, r.scrollHeight / 3);
    await heard;
    return r.scrollTop;
  });
  await page.keyboard.press("t");
  await page.keyboard.press("t");
  await expect
    .poll(() => ribbon.evaluate((r) => r.scrollTop))
    .toBeGreaterThan(down - 300);
  expect(await ribbon.evaluate((r) => r.scrollTop)).toBeLessThan(down + 300);
  await fit.click();
  await expect.poll(height).toBe(whole);
});

test("the Timeline has its toolbar beside a card of full height", async ({
  page,
}) => {
  const id = await makeJourney(page, CONCEPTS, ERAS);
  await page.goto(`/journeys/${id}`);
  await card(page).getByRole("button", { name: "Full height" }).click();
  await expect(page.locator(".canvas")).toHaveAttribute("data-full", "true");
  await page.keyboard.press("t");
  await expect(mapButton(page)).toBeVisible();
  await expect(view(page).getByRole("button", { name: "Fit" })).toBeVisible();
  await mapButton(page).click();
  await expect(card(page)).toBeVisible();
  await expect(page.locator(".canvas")).toHaveAttribute("data-full", "true");
});

test("the toolbar stays along the bottom at any zoom, beside a card of full height", async ({
  page,
}) => {
  const id = await makeJourney(page, CONCEPTS, ERAS);
  await page.setViewportSize({ width: 1440, height: 900 });
  await page.goto(`/journeys/${id}`);
  const toolbar = page.getByRole("navigation", { name: "Map", exact: true });
  const keys = page.getByRole("complementary", { name: "Keys" });
  const back = page.getByRole("button", { name: "Return to the text" });
  await expect(keys).toBeVisible();
  await card(page).getByRole("button", { name: "Full height" }).click();
  // The card stands on the toolbar, and the keys would lie over it.
  const bar = (await toolbar.boundingBox())!;
  expect([bar.x, bar.width, bar.y + bar.height]).toEqual([0, 1440, 900]);
  await expect(async () => {
    const text = (await card(page).boundingBox())!;
    expect(text.y + text.height).toBeLessThanOrEqual(bar.y);
  }).toPass();
  await expect(keys).toBeHidden();

  // Over the ground, as the wheel scrolls the text.
  const zoom = () =>
    page
      .locator(".canvas")
      .evaluate((c) => Number(c.style.getPropertyValue("--zoom")));
  await page.mouse.move(200, 620);
  await page.mouse.wheel(0, 120);
  await expect.poll(zoom).toBeLessThan(0.95);
  expect(await zoom()).toBeGreaterThan(0.75);
  await expect(keys).toBeVisible();
  await expect(toolbar).toBeVisible();
  for (let i = 0; i < 8; i++) await page.mouse.wheel(0, -120);
  await expect.poll(zoom).toBeGreaterThan(1.5);
  await expect(keys).toBeVisible();
  await expect(toolbar).toBeVisible();
  await page.screenshot({ path: test.info().outputPath("zoomed-in.png") });
  await back.click();
  await expect(back).toHaveCount(0);
  await expect(keys).toBeHidden();
  expect(await zoom()).toBe(1);
  await page.screenshot({ path: test.info().outputPath("full.png") });

  // The Timeline's is in the same place, and so is the switch between them.
  const at = (await timelineButton(page).boundingBox())!;
  await timelineButton(page).click();
  const its = view(page).getByRole("navigation", { name: "Timeline" });
  expect(await its.boundingBox()).toEqual(bar);
  expect(await timelineButton(page).boundingBox()).toEqual(at);
  await page.screenshot({ path: test.info().outputPath("timeline.png") });
});

test("looking at the Timeline and back leaves the map alone", async ({
  page,
}) => {
  const id = await makeJourney(page, CONCEPTS, ERAS);
  await page.goto(`/journeys/${id}`);
  await expect(card(page)).toBeVisible();
  // Pointing to the next stone, with the text still open.
  await page.keyboard.press("ArrowRight");
  const next = page.locator("button.pebble:focus");
  await expect(next).toHaveCount(1);
  const name = await next.innerText();
  await page.keyboard.press("t");
  await expect(view(page)).toBeVisible();
  await page.keyboard.press("Escape");
  await expect(view(page)).toHaveCount(0);
  await expect(card(page)).toBeVisible();
  await expect(next).toHaveText(name, { useInnerText: true });

  // A map moved until the stone pointed to is out of sight stays there.
  await page.keyboard.press("f");
  await expect(card(page)).toHaveCount(0);
  await page.mouse.move(640, 640);
  await page.mouse.down();
  await page.mouse.move(640, 40, { steps: 5 });
  await page.mouse.move(640, 0, { steps: 2 });
  await page.mouse.up();
  const place = () =>
    page
      .locator(".react-flow__viewport")
      .evaluate((v) => (v as HTMLElement).style.transform);
  const moved = await place();
  await page.keyboard.press("t");
  await expect(view(page)).toBeVisible();
  await page.keyboard.press("Escape");
  await expect(view(page)).toHaveCount(0);
  await page.waitForTimeout(500);
  expect(await place()).toBe(moved);
});

test("only the last Event chosen unfolds its branch", async ({ page }) => {
  const id = await makeJourney(
    page,
    {
      "One branch": [],
      "Other branch": [],
      "One leaf": [{ name: "A first thing", date: "1300" }],
      "Other leaf": [{ name: "A second thing", date: "1400" }],
    },
    [],
    { "One leaf": "One branch", "Other leaf": "Other branch" },
  );
  await page.goto(`/journeys/${id}`);
  await expect(card(page)).toBeVisible();
  await page.keyboard.press("f");
  for (const branch of ["One branch", "Other branch"]) {
    await stone(page, branch).focus();
    await page.keyboard.press("b");
  }
  await expect(stone(page, "One leaf")).toHaveCount(0);
  await expect(stone(page, "Other leaf")).toHaveCount(0);
  await page.keyboard.press("t");
  await event(page, "A first thing").click();
  await event(page, "A second thing").click();
  await page.keyboard.press("Escape");
  await expect(stone(page, "Other leaf")).toBeFocused();
  await expect(stone(page, "One leaf")).toHaveCount(0);
});

const ERA_CONCEPTS: Record<string, Dated[]> = {
  "Without a date": [],
  "Old kiln": [{ name: "A kiln is lit", date: "1210" }],
  "Long trade": [{ name: "Glass is traded", date: "1220/1295" }],
  "New kiln": [{ name: "A furnace opens", date: "1291-11-08" }],
};
const eraBar = (page: Page) => page.getByRole("region", { name: /^Era: / });
/** The names of the stones that are lit, or null when nothing is dimmed. */
const lit = (page: Page) =>
  page.evaluate((names) => {
    const stones = [
      ...document.querySelectorAll(
        ".react-flow__node:not(.folded) .stone:not([data-open])",
      ),
    ];
    if (!stones.some((s) => s.hasAttribute("data-dimmed"))) return null;
    return stones
      .filter((s) => !s.hasAttribute("data-dimmed"))
      .map((s) => names.find((n) => s.textContent.startsWith(n)))
      .toSorted((a, b) => String(a).localeCompare(String(b)));
  }, Object.keys(ERA_CONCEPTS));

test("an Era lights up its Concepts on the map, and leads to the next", async ({
  page,
}) => {
  const id = await makeJourney(
    page,
    ERA_CONCEPTS,
    [...ERAS, { name: "An empty era", date: "1400/1450" }],
    { "Old kiln": "Without a date" },
  );
  await page.goto(`/journeys/${id}`);
  await expect(card(page)).toBeVisible();
  await timelineButton(page).click();
  await view(page)
    .getByRole("button", { name: "Show on the map: The early trade" })
    .click();
  await expect(view(page)).toHaveCount(0);
  await expect(card(page)).toHaveCount(0);
  await expect(eraBar(page)).toBeFocused();
  await expect(eraBar(page).getByRole("status")).toHaveText(
    "The early trade1201 to 1290 · 2 Concepts",
  );
  await expect.poll(() => lit(page)).toEqual(["Long trade", "Old kiln"]);
  for (const name of ["Long trade", "Old kiln"])
    await expect(stone(page, name)).toBeInViewport({ ratio: 1 });
  // Ringed in the colour the bar has, which isn't the stones' own.
  const colours = await page.evaluate(() => {
    const colour = (e: Element, name: string) =>
      getComputedStyle(e).getPropertyValue(name).trim();
    const bar = document.querySelector(".era-bar")!;
    return [...document.querySelectorAll(".stone[data-era]")].map((s) => ({
      isBars: colour(s, "--era") === colour(bar, "--era"),
      ring: getComputedStyle(s).boxShadow,
    }));
  });
  expect(colours).toHaveLength(2);
  for (const { isBars, ring } of colours) {
    expect(isBars).toBe(true);
    expect(ring).toContain("rgb(47, 143, 91)");
  }
  await page.waitForTimeout(400);
  await page.screenshot({ path: test.info().outputPath("era.png") });
  const { violations } = await new AxeBuilder({ page })
    .withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa"])
    .analyze();
  expect(
    violations
      .filter((v) => v.impact === "serious" || v.impact === "critical")
      .map((v) => `${v.id}: ${v.nodes.map((n) => n.target.join(" ")).join()}`),
  ).toEqual([]);

  // To the next one, and no further: the last has nothing to light up.
  await eraBar(page)
    .getByRole("button", { name: "Next era: The island" })
    .click();
  await expect.poll(() => lit(page)).toEqual(["Long trade", "New kiln"]);
  const next = eraBar(page).getByRole("button", { name: /^Next era/ });
  await expect(next).toHaveAttribute("aria-disabled", "true");
  await expect(next).toBeFocused();

  // A card sets it aside while it is open.
  await stone(page, "New kiln").click();
  await expect(card(page)).toBeVisible();
  await expect(eraBar(page)).toHaveCount(0);
  await page.keyboard.press("f");
  await expect(card(page)).toHaveCount(0);
  await expect(eraBar(page)).toBeVisible();

  // So does the Timeline, and looking at it changes nothing.
  await page.keyboard.press("t");
  await expect(eraBar(page)).toHaveCount(0);
  await page.keyboard.press("t");
  await expect(eraBar(page)).toBeVisible();

  await page.keyboard.press("Escape");
  await expect(eraBar(page)).toHaveCount(0);
  await expect(page.locator("[data-stone]:focus")).toHaveCount(1);
  await expect.poll(() => lit(page)).toBeNull();

  // The stone that hides one of its Concepts stands for it, and stays collapsed.
  await stone(page, "Without a date").focus();
  await page.keyboard.press("b");
  await expect(stone(page, "Old kiln")).toHaveCount(0);
  await page.keyboard.press("t");
  await view(page)
    .getByRole("button", { name: "Show on the map: The early trade" })
    .click();
  await expect(eraBar(page).getByRole("status")).toHaveText(
    "The early trade1201 to 1290 · 2 Concepts, 1 folded away",
  );
  await expect.poll(() => lit(page)).toEqual(["Long trade", "Without a date"]);
});

test("an Era keeps its ring beside Cross-links, and closing it lights the whole map", async ({
  page,
}) => {
  const id = await makeJourney(page, ERA_CONCEPTS, ERAS, {}, [
    ["Old kiln", "New kiln"],
  ]);
  await page.goto(`/journeys/${id}`);
  await expect(card(page)).toBeVisible();
  await page.keyboard.press("f");
  await stone(page, "Old kiln").focus();
  await page.keyboard.press("t");
  await view(page)
    .getByRole("button", { name: "Show on the map: The early trade" })
    .click();
  await expect.poll(() => lit(page)).toEqual(["Long trade", "Old kiln"]);
  // Pointing at one of them shows what it is linked to, and the ring still says which are the Era's.
  await stone(page, "Old kiln").hover();
  await expect.poll(() => lit(page)).toContain("New kiln");
  await expect(page.locator(".stone[data-era]")).toHaveCount(2);
  await page.mouse.move(640, 5);
  await expect.poll(() => lit(page)).toEqual(["Long trade", "Old kiln"]);

  // With the pointer away, the Concept pointed to by the keyboard would dim the rest once more.
  await page.keyboard.press("Escape");
  await expect(eraBar(page)).toHaveCount(0);
  await expect(stone(page, "Old kiln")).toBeFocused();
  await expect(stone(page, "Old kiln")).toBeInViewport({ ratio: 1 });
  await expect.poll(() => lit(page)).toBeNull();
  await expect(page.locator(".stone[data-era]")).toHaveCount(0);
});

test("an Era stays in sight as the window changes", async ({ page }) => {
  const id = await makeJourney(page, ERA_CONCEPTS, ERAS);
  await page.goto(`/journeys/${id}`);
  await expect(card(page)).toBeVisible();
  await timelineButton(page).click();
  await view(page)
    .getByRole("button", { name: "Show on the map: The early trade" })
    .click();
  for (const size of [
    { width: 390, height: 844 },
    { width: 844, height: 390 },
    { width: 1280, height: 720 },
  ]) {
    await page.setViewportSize(size);
    for (const name of ["Long trade", "Old kiln"])
      await expect(stone(page, name)).toBeInViewport({ ratio: 0.99 });
    const bar = (await eraBar(page).boundingBox())!;
    for (const name of ["Long trade", "Old kiln"]) {
      const at = (await stone(page, name).boundingBox())!;
      expect(at.y + at.height).toBeLessThanOrEqual(bar.y);
    }
  }
});

test("a dated topic that is folded away lights the stone in front of it", async ({
  page,
}) => {
  const id = await makeJourney(
    page,
    {
      ...ERA_CONCEPTS,
      [UNEXPLORED]: [{ name: "Something unread", date: "1410" }],
    },
    [...ERAS, { name: "A later age", date: "1400/1450" }],
    { "New kiln": "Without a date" },
  );
  await page.goto(`/journeys/${id}`);
  await expect(card(page)).toBeVisible();
  // Away from the start, whose topics then fold behind it.
  await page.keyboard.press("f");
  await stone(page, "New kiln").click();
  await expect(card(page).getByRole("heading", { level: 1 })).toHaveText(
    "New kiln",
  );
  await page.keyboard.press("t");
  await view(page)
    .getByRole("button", { name: "Show on the map: A later age" })
    .click();
  await expect(eraBar(page).getByRole("status")).toHaveText(
    "A later age1400 to 1450 · 1 Concept, 1 folded away",
  );
  const ringed = page.locator(".stone[data-era]");
  await expect(ringed).toHaveCount(1);
  await expect(ringed).toContainText("Obsidian");
  await expect(ringed).toBeInViewport({ ratio: 1 });
});

test("a Bridge built while an Era is lit takes its place", async ({ page }) => {
  const id = await makeJourney(page, ERA_CONCEPTS, ERAS);
  await page.goto(`/journeys/${id}`);
  await expect(card(page)).toBeVisible();
  await timelineButton(page).click();
  await view(page)
    .getByRole("button", { name: "Show on the map: The early trade" })
    .click();
  await expect(eraBar(page)).toBeVisible();
  await page.getByRole("button", { name: /^Map options/ }).click();
  await page.getByRole("button", { name: /^Build a bridge/ }).click();
  const panel = page.getByRole("complementary", { name: /^Build a bridge/ });
  await panel.getByRole("tab", { name: "New topic" }).click();
  const topic = panel.getByRole("textbox", { name: "Topic", exact: true });
  await topic.fill("Jazz harmony");
  await topic.press("Enter");
  // The panel took room from the map, and the Era is still in it.
  await expect(eraBar(page)).toBeVisible();
  await panel.getByRole("button", { name: "Bridge it" }).click();
  await expect(
    page.getByRole("region", { name: "Bridge", exact: true }),
  ).toContainText("to Jazz harmony");
  await expect(eraBar(page)).toHaveCount(0);
  await expect(page.locator(".stone[data-era]")).toHaveCount(0);
});

test("on a phone an Era fits the screen, above the toolbar", async ({
  page,
}) => {
  await page.setViewportSize({ width: 390, height: 844 });
  const id = await makeJourney(page, ERA_CONCEPTS, ERAS);
  await page.goto(`/journeys/${id}`);
  await expect(card(page)).toBeVisible();
  await page.getByRole("button", { name: /^Map options/ }).click();
  await timelineButton(page).click();
  await view(page)
    .getByRole("button", { name: "Show on the map: The early trade" })
    .click();
  await expect.poll(() => lit(page)).toEqual(["Long trade", "Old kiln"]);
  await page.waitForTimeout(400);
  await page.screenshot({ path: test.info().outputPath("era-phone.png") });
  const bar = (await eraBar(page).boundingBox())!;
  const toolbar = (await page
    .getByRole("navigation", { name: "Map" })
    .boundingBox())!;
  expect(bar.x).toBeGreaterThanOrEqual(0);
  expect(bar.x + bar.width).toBeLessThanOrEqual(390);
  expect(bar.y + bar.height).toBeLessThanOrEqual(toolbar.y);
  for (const name of ["Long trade", "Old kiln"]) {
    const at = (await stone(page, name).boundingBox())!;
    expect(at.x).toBeGreaterThanOrEqual(0);
    expect(at.x + at.width).toBeLessThanOrEqual(390);
    expect(at.y + at.height).toBeLessThanOrEqual(bar.y);
  }
  // Choosing an Event afterwards leaves the Era.
  await page.getByRole("button", { name: /^Map options/ }).click();
  await timelineButton(page).click();
  await event(page, "A furnace opens").click();
  await view(page)
    .getByRole("button", { name: "Read on the map", exact: true })
    .click();
  await expect(
    card(page).getByRole("heading", { name: "New kiln" }),
  ).toBeVisible();
  await expect(eraBar(page)).toHaveCount(0);
});

test("a journey's lock shows on the Timeline too, and lets go there", async ({
  page,
}) => {
  const id = await makeJourney(page, CONCEPTS, ERAS);
  const locked = await page.request.put(`/api/journeys/${id}/lock`);
  expect(locked.ok(), await locked.text()).toBe(true);
  await page.goto(`/journeys/${id}`);
  await timelineButton(page).click();
  const note = page.locator(".lock-note");
  await expect(note).toBeVisible();
  await page.screenshot({ path: test.info().outputPath("locked.png") });
  // What goes wrong is said here.
  await page.route("**/lock", (route) => route.abort());
  await note.getByRole("button", { name: "Unlock" }).click();
  await expect(note.getByRole("alert")).toBeVisible();
  await page.unroute("**/lock");
  await note.getByRole("button", { name: "Unlock" }).click();
  await expect(note).toHaveCount(0);
});

test("a press finds the dot under it among many, and the list still leads", async ({
  page,
}) => {
  const id = await makeJourney(page, {
    Crowd: Array.from({ length: 40 }, (_, i) => ({
      name: `Day ${i} of many`,
      date: `${1500 + i * 2}-03-04`,
    })),
    "Far away": [
      { name: "Long before", date: "1000" },
      { name: "Not agreed", date: "1200-05-06?" },
      { name: "Agreed", date: "1300-05-06" },
      { name: "Long after", date: "2000-01-01" },
    ],
  });
  await page.goto(`/journeys/${id}`);
  await timelineButton(page).click();
  await expect(view(page).locator(".mark")).toHaveCount(44);
  // What a press or a tooltip would find, at each dot and a little to every side of it.
  const wrong = await view(page)
    .locator(".mark")
    .evaluateAll((marks) =>
      marks.flatMap((mark) => {
        const box = mark.querySelector("circle")!.getBoundingClientRect();
        const [x, y] = [box.x + box.width / 2, box.y + box.height / 2];
        const { tip } = (mark as HTMLElement).dataset;
        return [
          [0, 0],
          [2.5, 0],
          [-2.5, 0],
          [0, 2.5],
          [0, -2.5],
        ].flatMap(([dx, dy]) => {
          const on = document
            .elementFromPoint(x + dx, y + dy)
            ?.closest<HTMLElement>("[data-tip]")?.dataset.tip;
          return on === tip ? [] : [`${tip}: ${on}`];
        });
      }),
    );
  expect(wrong).toEqual([]);

  // A year, or a day not everyone agrees on, doesn't look like a day that is known.
  const dashes = (name: string) =>
    view(page)
      .locator(`.mark[data-tip^="${name}"] circle`)
      .evaluate((c) => getComputedStyle(c).strokeDasharray);
  expect(await dashes("Long before")).not.toBe("none");
  expect(await dashes("Not agreed")).not.toBe("none");
  expect(await dashes("Agreed")).toBe("none");
  await page.screenshot({ path: test.info().outputPath("dots.png") });

  // Pressing what is chosen already changes nothing, and the ribbon still follows the list.
  const dot = view(page).locator('.mark[data-tip^="Day 7 "] circle');
  await dot.click();
  await expect(event(page, "Day 7 ")).toBeFocused();
  await page.screenshot({ path: test.info().outputPath("chosen.png") });
  await dot.click();
  for (let i = 0; i < 5; i++)
    await view(page).getByRole("button", { name: "Stretch time" }).click();
  await event(page, "Long after").click();
  await expect(
    view(page).locator('.mark[data-tip^="Long after"]'),
  ).toBeInViewport();
});

test("only dates without a current citation are marked as claims", async ({
  page,
}) => {
  const quote = "A scripted passage that introduces";
  const id = await makeJourney(
    page,
    {
      Glassworks: [
        { name: "Opening", date: "1291", quote },
        { name: "Expansion", date: "1300" },
        { name: "Closure", date: "1310", quote: "It closed in 1310." },
      ],
    },
    [],
    {},
    [],
    true,
  );
  await page.goto(`/journeys/${id}`);
  await expect(card(page)).toBeVisible();
  await timelineButton(page).click();
  const opening = event(page, "Opening");
  await expect(opening).toHaveAccessibleName("Opening 1291");
  await expect(event(page, "Expansion")).toHaveAccessibleName(/claim/);
  await expect(event(page, "Closure")).toHaveAccessibleName(/claim/);
  await opening.click();
  for (const words of ["", quote]) {
    await view(page).getByRole("button", { name: "Edit", exact: true }).click();
    await view(page).getByLabel("Words that say so").fill(words);
    await view(page).getByRole("button", { name: "Save", exact: true }).click();
    await expect(opening).toHaveAccessibleName(
      words ? "Opening 1291" : /claim/,
    );
  }
});

test("a reader corrects an Event, and removes one", async ({ page }) => {
  const id = await makeJourney(page, CONCEPTS, ERAS);
  await page.goto(`/journeys/${id}`);
  await expect(card(page)).toBeVisible();
  await timelineButton(page).click();
  await event(page, "A ship is lost").click();
  const edit = view(page).getByRole("button", { name: "Edit", exact: true });
  await edit.click();
  const form = view(page).getByRole("form", { name: "Edit A ship is lost" });
  const when = form.getByLabel("When");
  const save = form.getByRole("button", { name: "Save" });
  await expect(form.getByLabel("What happened")).toBeFocused();
  // Its keys are its own: none leaves the Timeline, or chooses another Event.
  await page.keyboard.press("End");
  await page.keyboard.type(" at sea");
  await expect(form.getByLabel("What happened")).toHaveValue(
    "A ship is lost at sea",
  );
  await page.keyboard.press("Escape");
  await expect(form).toHaveCount(0);
  await expect(edit).toBeFocused();

  // The date is read as it is typed, and what can't be read isn't saved.
  await edit.click();
  await expect(when).toHaveValue("1250~");
  await expect(form.getByText("Reads as about 1250.")).toBeVisible();
  await when.fill("1295-02-30");
  await expect(save).toBeDisabled();
  await when.fill("1295-06");
  await expect(form.getByText("Reads as June 1295.")).toBeVisible();
  // The server says why when it refuses, and nothing typed is lost.
  await form.getByLabel("Words that say so").fill("words that no Passage has");
  await save.press("Enter");
  await expect(form.getByRole("alert")).toContainText("aren't in any Passage");
  await expect(save).toBeFocused();
  await form.getByLabel("Words that say so").fill("");
  const expectAccessible = async () => {
    const { violations } = await new AxeBuilder({ page })
      .include(".event-more")
      .withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa"])
      .analyze();
    expect(violations.map((v) => v.id)).toEqual([]);
  };
  await expectAccessible();
  await save.click();
  await expect(form).toHaveCount(0);
  // It has moved to the other Era, still open and with the focus.
  const row = event(page, "A ship is lost");
  await expect(row).toBeFocused();
  await expect(row).toHaveText("A ship is lostJune 1295 (claim)");
  await expect(row).toHaveAttribute("aria-expanded", "true");
  await expect(view(page).getByText(/Corrected by/)).toBeVisible();

  // Removing asks first.
  const remove = view(page).getByRole("button", { name: "Remove…" });
  await remove.click();
  await expect(
    view(page).getByRole("button", { name: "Keep", exact: true }),
  ).toBeFocused();
  await expectAccessible();
  await page.keyboard.press("Escape");
  await expect(remove).toBeFocused();
  await remove.click();
  await view(page).getByRole("button", { name: "Remove", exact: true }).click();
  await expect(row).toHaveCount(0);
  await expect(
    view(page).getByRole("heading", { name: "4 Events" }),
  ).toBeVisible();
  await expect(event(page, "A private recipe")).toBeFocused();
});

test("a correction isn't saved over a newer one, or over nothing", async ({
  page,
}) => {
  const id = await makeJourney(page, CONCEPTS, ERAS);
  await page.goto(`/journeys/${id}`);
  await expect(card(page)).toBeVisible();
  await timelineButton(page).click();
  await event(page, "A ship is lost").click();
  const edit = view(page).getByRole("button", { name: "Edit", exact: true });
  const form = view(page).getByRole("form");
  await edit.click();
  await form.getByLabel("What happened").fill("A ship sinks");

  // Somebody else corrects its date meanwhile.
  const timeline = `/api/journeys/${id}/timeline`;
  const { events } = await (await page.request.get(timeline)).json();
  const ship = events.find((e: any) => e.name === "A ship is lost");
  const address = `${timeline}/events/${ship.id}`;
  const headers = { "X-Requested-With": "XMLHttpRequest" };
  const put = await page.request.put(address, {
    headers,
    data: { name: ship.name, date: "1251" },
  });
  expect(put.ok(), await put.text()).toBe(true);
  await form.getByRole("button", { name: "Save" }).click();
  await expect(form.getByRole("alert")).toContainText("corrected since");
  await form.getByRole("button", { name: "Cancel" }).click();
  await expect(event(page, "A ship is lost")).toHaveText(
    "A ship is lost1251 (claim)",
  );

  await edit.click();
  await form.getByLabel("What happened").fill("A ship sinks");
  expect((await page.request.delete(address, { headers })).ok()).toBe(true);
  await form.getByRole("button", { name: "Save" }).click();
  await expect(form.getByRole("alert")).toContainText("isn't there any more");
  await form.getByRole("button", { name: "Cancel" }).click();
  await expect(event(page, "A ship is lost")).toHaveCount(0);
  await expect(event(page, "A furnace opens")).toBeFocused();
});

test("removing the only Event goes back to the map", async ({ page }) => {
  const id = await makeJourney(page, {
    "First glass": [{ name: "Glass is traded", date: "1201" }],
  });
  await page.goto(`/journeys/${id}`);
  await expect(card(page)).toBeVisible();
  await timelineButton(page).click();
  await event(page, "Glass is traded").click();
  await view(page).getByRole("button", { name: "Remove…" }).click();
  await view(page).getByRole("button", { name: "Remove", exact: true }).click();
  await expect(view(page)).toHaveCount(0);
  await expect(stone(page, "First glass")).toBeFocused();
  await expect(timelineButton(page)).toHaveCount(0);
});

test("a journey without dates has no Timeline", async ({ page }) => {
  const id = await makeJourney(page, { "Without a date": [] });
  const asked = page.waitForResponse(`**/api/journeys/${id}/timeline`);
  await page.goto(`/journeys/${id}`);
  await asked;
  await expect(card(page)).toBeVisible();
  await expect(timelineButton(page)).toHaveCount(0);
  await page.keyboard.press("t");
  await expect(view(page)).toHaveCount(0);
  await expect(card(page)).toBeVisible();
});

test("a public link shows every Event, and nothing to edit them", async ({
  page,
}) => {
  const id = await makeJourney(page, CONCEPTS, ERAS);
  const link = await page.request.put(`/api/journeys/${id}/public`, {
    data: {},
  });
  expect(link.ok(), await link.text()).toBe(true);
  const { publicLink } = await (
    await page.request.get(`/api/journeys/${id}`)
  ).json();
  await page.goto(`/p/${/[\w-]{43}/.exec(JSON.stringify(publicLink))![0]}`);
  await expect(card(page)).toBeVisible();
  await timelineButton(page).click();
  await expect(
    view(page).getByRole("heading", { name: "5 Events" }),
  ).toBeVisible();
  await expect(event(page, "A private recipe")).toBeVisible();
  await event(page, "A furnace opens").click();
  await expect(view(page).getByRole("button", { name: "Edit" })).toHaveCount(0);
  await view(page).getByRole("button", { name: "Read" }).click();
  await expect(card(page).getByRole("heading", { level: 1 })).toHaveText(
    "Second glass",
  );
  // Its card leads back to any of them.
  await turnTo(card(page), "Events");
  await cardEvent(page, "A private recipe").click();
  await expect(event(page, "A private recipe")).toBeFocused();
});

test("on a phone the list is under the ribbon", async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  const id = await makeJourney(page, CONCEPTS, ERAS);
  await page.goto(`/journeys/${id}`);
  await expect(card(page)).toBeVisible();
  // The toolbar has no room for the switch, so it is with the other options, beside the text too.
  const options = page.getByRole("button", { name: /^Map options/ });
  await expect(timelineButton(page)).toHaveCount(0);
  await options.click();
  await timelineButton(page).click();
  const backToText = page.getByRole("button", { name: "Back to the text" });
  await expect(backToText).toBeFocused();
  await backToText.click();
  await expect(card(page)).toBeVisible();
  await mapButton(page).click();
  await options.click();
  await timelineButton(page).click();
  await expect(mapButton(page)).toBeFocused();
  const ribbon = (await view(page).locator(".timeline-scroll").boundingBox())!;
  const list = (await view(page).locator(".timeline-list").boundingBox())!;
  expect(list.y).toBeGreaterThanOrEqual(ribbon.y + ribbon.height - 1);
  expect(list.width).toBeGreaterThan(380);
  // Every one of them can be brought clear of the toolbar.
  await event(page, "A private recipe").click();
  const read = view(page).getByRole("button", { name: "Read" });
  await read.click();
  await expect(card(page).getByRole("heading", { level: 1 })).toHaveText(
    "Second glass",
  );
});

test.describe("by touch", () => {
  test.use({ hasTouch: true, viewport: { width: 360, height: 740 } });
  test("on a phone the card leads to its Events", async ({ page }) => {
    const id = await makeJourney(
      page,
      {
        [START]: [
          { name: "Glass is found", date: "1100" },
          {
            name: "A long argument over who may sell it, and where",
            date: "1201~/1300?",
          },
        ],
        "First glass": [{ name: "A ship is lost", date: "1250" }],
      },
      [],
      {},
      [],
      true,
    );
    await page.goto(`/journeys/${id}`);
    // Beside the three others, on a narrow phone.
    await expect(card(page).getByRole("tab")).toHaveCount(4);
    const tab = (await eventsTab(page).boundingBox())!;
    expect(tab.x + tab.width).toBeLessThanOrEqual(345);
    expect(tab.height).toBeLessThan(50);
    await turnTo(card(page), "Events");
    const long = cardEvent(page, "A long argument");
    await long.scrollIntoViewIfNeeded();
    // Wide enough for a finger, and no wider than the screen.
    const box = (await long.boundingBox())!;
    expect(box.height).toBeGreaterThanOrEqual(44);
    expect(box.x + box.width).toBeLessThanOrEqual(345);
    await page.screenshot({ path: test.info().outputPath("card.png") });
    await long.tap();
    await expect(event(page, "A long argument")).toBeInViewport();
    await expect(
      view(page).locator('.mark[data-on][data-tip^="A long"]'),
    ).toBeInViewport();
    await page.getByRole("button", { name: "Back to the text" }).tap();
    await expect(eventsPanel(page)).toBeFocused();
    await expect(long).toBeInViewport();

    // A list put away comes back with the Event chosen.
    await long.tap();
    const toggle = view(page).getByRole("button", { name: "List of Events" });
    await toggle.tap();
    await expect(event(page, "A long argument")).toBeHidden();
    await page.getByRole("button", { name: "Back to the text" }).tap();
    await cardEvent(page, "Glass is found").tap();
    await expect(event(page, "Glass is found")).toBeFocused();
    await expect(event(page, "Glass is found")).toBeInViewport();
  });
});

test("on a phone the list can be put away, and stays so", async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 740 });
  const id = await makeJourney(page, CONCEPTS, ERAS);
  await page.goto(`/journeys/${id}`);
  await page.getByRole("button", { name: /^Map options/ }).click();
  await timelineButton(page).click();
  const list = view(page).getByRole("heading", { name: "5 Events" });
  const toggle = view(page).getByRole("button", { name: "List of Events" });
  const ribbon = view(page).locator(".timeline-scroll");
  await expect(list).toBeVisible();
  // The toolbar has room for it on a narrow phone.
  const at = (await toggle.boundingBox())!;
  expect(at.x + at.width).toBeLessThanOrEqual(360);
  // It runs along the bottom of the screen, and the list stands on it.
  const toolbar = view(page).getByRole("navigation", { name: "Timeline" });
  const bar = (await toolbar.boundingBox())!;
  expect([bar.x, bar.width, bar.y + bar.height]).toEqual([0, 360, 740]);
  const side = (await view(page).locator(".timeline-side").boundingBox())!;
  expect(side.y + side.height).toBeCloseTo(bar.y, 0);

  await toggle.click();
  await expect(list).toBeHidden();
  await expect(toggle).toHaveAttribute("aria-expanded", "false");
  await expect
    .poll(async () => (await ribbon.boundingBox())!.height)
    .toBeCloseTo(bar.y, 0);
  expect((await toolbar.boundingBox())!).toEqual(bar);
  // An Event chosen meanwhile is the one the list comes back at.
  await view(page).locator('.mark[data-tip^="A furnace opens"]').click();
  await expect(list).toBeHidden();
  await page.screenshot({ path: test.info().outputPath("list-hidden.png") });

  // It stays away while the reader is at the map, and takes nothing from a wide window.
  await page.keyboard.press("t");
  await expect(view(page)).toHaveCount(0);
  await page.keyboard.press("t");
  await expect(list).toBeHidden();
  await page.setViewportSize({ width: 1280, height: 800 });
  await expect(list).toBeVisible();
  await expect(toggle).toBeHidden();
  await page.setViewportSize({ width: 360, height: 740 });
  await toggle.click();
  await expect(event(page, "A furnace opens")).toBeInViewport();
  await page.screenshot({ path: test.info().outputPath("list-shown.png") });

  // On its side the list is beside the ribbon, and both stand on the toolbar.
  await page.setViewportSize({ width: 740, height: 360 });
  const wide = (await toolbar.boundingBox())!;
  expect([wide.x, wide.width, wide.y + wide.height]).toEqual([0, 740, 360]);
  const beside = (await view(page).locator(".timeline-side").boundingBox())!;
  expect(beside.x).toBeGreaterThan(300);
  expect(beside.y + beside.height).toBeCloseTo(wide.y, 0);
  await page.screenshot({ path: test.info().outputPath("on-its-side.png") });
});

test("500 Events open and stretch without a wait", async ({ page }) => {
  const concepts = Object.fromEntries(
    Array.from({ length: 25 }, (_, c) => [
      `Glasshouse ${c}`,
      Array.from({ length: 20 }, (_, e) => {
        const year = 1300 + ((c * 97 + e * 31) % 600);
        return {
          name: `Event ${c}.${e} at the glasshouse`,
          date: e % 4 ? `${year}` : `${year}/${year + 3 + e}`,
        };
      }),
    ]),
  );
  const id = await makeJourney(page, concepts, [
    { name: "All of it", date: "1300/1900" },
  ]);
  await page.goto(`/journeys/${id}`);
  await expect(timelineButton(page)).toBeVisible();
  /** From a press to the first frame drawn after it, inside the page. */
  const took = (name: string) =>
    page.evaluate(async (label) => {
      const button = [...document.querySelectorAll("button")].find(
        (b) =>
          !b.closest("[hidden]") &&
          (b.getAttribute("aria-label") ?? b.textContent) === label,
      )!;
      const start = performance.now();
      button.click();
      await new Promise((done) =>
        requestAnimationFrame(() => requestAnimationFrame(done)),
      );
      return performance.now() - start;
    }, name);
  const times = [await took("Timeline")];
  await expect(
    view(page).getByRole("heading", { name: "500 Events" }),
  ).toBeVisible();
  await expect(view(page).locator(".mark")).toHaveCount(500);
  for (let i = 0; i < 6; i++) times.push(await took("Stretch time"));
  test.info().annotations.push({
    type: "milliseconds",
    description: times.map(Math.round).join(", "),
  });
  // Far less on a quiet computer. This leaves room for a busy one, and still fails if it ever draws all it could.
  for (const time of times) expect(time).toBeLessThan(1500);
  // Only what is near is drawn, however long the ribbon.
  expect(await view(page).locator(".event-label").count()).toBeLessThan(250);
  await event(page, "Event 24.19 at the glasshouse").click();
  await expect(
    view(page).locator('.mark[data-tip^="Event 24.19 "]'),
  ).toBeInViewport();
});
