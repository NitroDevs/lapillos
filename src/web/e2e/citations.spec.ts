import { expect, test, type Locator, type Page } from "@playwright/test";
import { turnTo } from "./card";

// The server may take a citation out of text that is open, a little after writing it, when its Passage doesn't support
// the sentence (docs/using-the-app.md, "Checking citations"). Here the page is answered with such text before and after:
// the server's own tests cover what it takes out.

const unique = () => `x${Date.now().toString(36)}`;
const card = (page: Page) => page.locator('article.card[aria-hidden="false"]');
const cite = (page: Page, shown: number, nth = 0) =>
  card(page).locator(`button[data-citation="${shown}"]`).nth(nth);
const note = (page: Page) => card(page).locator("aside.note");

const LONG = Array.from(
  { length: 12 },
  (_, i) =>
    `Paragraph ${i + 1} goes on for a while, so that there is enough to scroll through on any screen, line after line.`,
).join("\n\n");
const BEFORE = `Ash falls first.[1] Then it hardens, [1] in layers.[2]\n\n${LONG}\n\nRead this line.[2]`;
/** Each Passage's citations, with the space before one within a sentence. */
const GONE = { 1: / ?\[1\]/g, 2: /\[2\]/g };

/** The open note is under the first citation of Passage 2. */
const expectRightUnder = (page: Page) =>
  expect
    .poll(async () => {
      const at = (await cite(page, 2).boundingBox())!;
      const below = (await note(page).boundingBox())!;
      return Math.round(below.y - at.y - at.height);
    })
    .toBe(14);

/**
 * The text has stopped scrolling. A note scrolls smoothly into view as it opens, and a step of that on its way is added
 * to wherever a test scrolls to meanwhile.
 */
const expectStill = (text: Locator) =>
  expect
    .poll(async () => {
      const before = await text.evaluate((t) => t.scrollTop);
      await text.page().waitForTimeout(200);
      return (await text.evaluate((t) => t.scrollTop)) - before;
    })
    .toBe(0);

/**
 * Opens a Concept of two Sections: the first cites two Passages and has a picture, the second cites one. What is
 * returned takes the first Passage and the picture away, as the server would, and waits until the page has heard.
 */
async function openCited(
  page: Page,
  { isTall = false, goes = 1 }: { isTall?: boolean; goes?: 1 | 2 } = {},
) {
  let isChecked = false;
  await page.route("https://upload.wikimedia.org/**", (route) =>
    route.fulfill({
      contentType: "image/svg+xml",
      body: '<svg xmlns="http://www.w3.org/2000/svg" width="96" height="64"/>',
    }),
  );
  await page.route(/\/concepts\/[\w-]+\/sections$/, async (route) => {
    const response = await route.fetch();
    const [section] = await response.json();
    const passage = (number: number, text: string) => ({
      ...section.passages[0],
      number,
      text,
      heading: `Part ${text}`,
    });
    const [one, two, three] = ["one", "two", "three"];
    await route.fulfill({
      response,
      json: [
        {
          ...section,
          text: isChecked ? BEFORE.replace(GONE[goes], "") : BEFORE,
          passages: [passage(1, one), passage(2, two)].filter(
            (p) => !isChecked || p.number !== goes,
          ),
          media: isChecked ? null : section.media,
          asset: isChecked
            ? null
            : { ...section.asset, ...(isTall && { width: 64, height: 96 }) },
        },
        { ...section, text: "And so on.[1]", passages: [passage(1, three)] },
      ],
    });
  });
  await page.goto("/");
  await page
    .getByLabel("What are you curious about?")
    .fill(`Welded tuff ${unique()}`);
  await page.locator(".source-picker summary").click();
  await page.getByLabel(/^Use Wikipedia/).check();
  await page.getByRole("button", { name: "Explore", exact: true }).click();
  await expect(card(page).getByRole("status")).toHaveText("Reading");
  await expect(card(page).getByRole("figure")).toBeVisible();
  await page.waitForLoadState("networkidle");
  await page.clock.install();
  await page.reload();
  await expect(cite(page, 3)).toBeVisible();
  return async () => {
    isChecked = true;
    await page.route(/\/api\/journeys\/[0-9a-f-]{36}$/, async (route) => {
      const { "if-none-match": _, ...headers } = route.request().headers();
      const response = await route.fetch({ headers });
      await route.fulfill({
        json: {
          ...(await response.json()),
          updatedAt: "2030-01-01T00:00:00Z",
        },
        headers: { ETag: '"checked"' },
      });
    });
    // The page looks for changes every 8 seconds.
    await page.clock.fastForward(8000);
    // Without the second Passage, the later Section's number goes down.
    await expect(cite(page, goes === 1 ? 1 : 3)).toHaveCount(0);
  };
}

test("a citation that goes takes its open note with it, and the picture folds away", async ({
  page,
}) => {
  const check = await openCited(page);
  await cite(page, 1).focus();
  await page.keyboard.press("Enter");
  await expect(note(page)).toContainText("one");
  await check();
  await expect(note(page)).toHaveCount(0);
  await expect(
    card(page).locator('[aria-expanded="true"][data-citation]'),
  ).toHaveCount(0);
  // The keyboard stays in the text.
  await expect(
    card(page).getByRole("tabpanel", { name: "Read" }),
  ).toBeFocused();
  await expect(card(page).getByRole("figure")).toHaveCount(0);
});

test("a note on a citation that stays goes on, with the keyboard where it was", async ({
  page,
}) => {
  // The text runs beside a tall picture, so it moves as that goes.
  const check = await openCited(page, { isTall: true });
  await cite(page, 2).focus();
  await page.keyboard.press("Enter");
  await expect(note(page)).toContainText("two");
  await check();
  await expect(note(page)).toContainText("two");
  await expect(cite(page, 2)).toBeFocused();
  await expect(cite(page, 2)).toHaveAttribute("aria-expanded", "true");
  await expect(cite(page, 2, 1)).toHaveAttribute("aria-expanded", "false");
  // Though the picture and the words before it have gone.
  await expectRightUnder(page);
  await page.keyboard.press("Escape");
  await expect(note(page)).toHaveCount(0);
  await expect(cite(page, 2)).toBeFocused();
});

test("the line being read stays in place as the picture above it goes", async ({
  page,
}) => {
  const check = await openCited(page);
  const line = card(page).getByText("Read this line.");
  await line.scrollIntoViewIfNeeded();
  const before = (await line.boundingBox())!.y;
  await check();
  await expect(card(page).getByRole("figure")).toHaveCount(0);
  expect(Math.abs((await line.boundingBox())!.y - before)).toBeLessThan(4);
});

test("a Passage being read under Sources stays open as its number goes down", async ({
  page,
}) => {
  const check = await openCited(page, { goes: 2 });
  await turnTo(card(page), "Sources");
  const passage = card(page).locator("details", { hasText: "Part three" });
  await passage.locator("summary").click();
  await expect(passage).toHaveAttribute("data-passages", "3");
  await expect(passage).toHaveAttribute("open", "");
  await check();
  await expect(card(page).locator("details")).toHaveCount(2);
  await expect(passage).toHaveAttribute("data-passages", "2");
  await expect(passage).toHaveAttribute("open", "");
});

test("the keyboard stays under Sources when the Passage it is on goes", async ({
  page,
}) => {
  const check = await openCited(page);
  await turnTo(card(page), "Sources");
  const passage = card(page).locator("details", { hasText: "Part one" });
  await passage.locator("summary").focus();
  await check();
  await expect(passage).toHaveCount(0);
  await expect(
    card(page).getByRole("tabpanel", { name: /^Sources/ }),
  ).toBeFocused();
});

test("a note left open for another tab is there again on coming back", async ({
  page,
}) => {
  const check = await openCited(page);
  await cite(page, 2).focus();
  await page.keyboard.press("Enter");
  await expect(note(page)).toBeVisible();
  // By keyboard, as a press outside a note closes it.
  await card(page).getByRole("tab", { name: "Read" }).focus();
  await page.keyboard.press("ArrowRight");
  await expect(note(page)).toBeHidden();
  await check();
  await page.keyboard.press("ArrowLeft");
  await expect(note(page)).toBeVisible();
  await expectRightUnder(page);
});

test("a note scrolled away from doesn't bring the reader back as it finds its place", async ({
  page,
}) => {
  // The text runs beside a tall picture, so the note moves as that goes.
  const check = await openCited(page, { isTall: true });
  const text = card(page).getByRole("tabpanel", { name: "Read" });
  await cite(page, 2, 1).focus();
  await page.keyboard.press("Enter");
  await expect(note(page)).toBeInViewport();
  await expectStill(text);
  await text.evaluate((t) => t.scrollTo({ top: 0, behavior: "instant" }));
  await expect(note(page)).not.toBeInViewport();
  await check();
  await page.clock.runFor(1000);
  await expect(card(page).getByRole("figure")).toHaveCount(0);
  expect(await text.evaluate((t) => t.scrollTop)).toBe(0);
});

test("a picture in view folds away with what came with it, rather than let the text jump", async ({
  page,
}) => {
  const check = await openCited(page);
  await expect(card(page).getByRole("figure")).toBeInViewport();
  await expect(
    card(page).getByRole("list", { name: "Sound, film and documents" }),
  ).toBeVisible();
  const seen = page.evaluate(async () => {
    const heights: number[] = [];
    // By the page's own clock, which the check moves on.
    const until = performance.now() + 60_000;
    for (;;) {
      const figure = document.querySelector<HTMLElement>("figure.picture");
      if (!figure || performance.now() > until) return heights;
      heights.push(figure.offsetHeight);
      await new Promise((r) => requestAnimationFrame(r));
    }
  });
  await check();
  await page.clock.runFor(1000);
  await expect(card(page).getByRole("figure")).toHaveCount(0);
  await expect(
    card(page).getByRole("list", { name: "Sound, film and documents" }),
  ).toHaveCount(0);
  const heights = await seen;
  expect(heights.some((h) => h > 0 && h < heights[0] * 0.8)).toBe(true);
});

test("a stream event this page doesn't know is passed over", async ({
  page,
}) => {
  await page.route(/\/concepts\/[\w-]+\/explore$/, async (route) => {
    // The browser says so of the page's own requests, and the server refuses those of other sites.
    const headers = {
      ...route.request().headers(),
      "sec-fetch-site": "same-origin",
    };
    const response = await route.fetch({ headers });
    const lines = (await response.text()).trim().split("\n");
    lines.splice(-1, 0, JSON.stringify({ type: "fromALaterServer" }));
    await route.fulfill({ response, body: `${lines.join("\n")}\n` });
  });
  const name = `Welded tuff ${unique()}`;
  await page.goto("/");
  await page.getByLabel("What are you curious about?").fill(name);
  await page.getByRole("button", { name: "Explore", exact: true }).click();
  await expect(card(page).getByRole("status")).toHaveText("Reading");
  await expect(
    card(page).getByRole("button", { name: "Tell me more" }),
  ).toBeEnabled();
  // It would have been taken off the map.
  await page.getByRole("button", { name: /^Obsidian/ }).click();
  await expect(card(page)).toContainText("Obsidian is explained here");
  await expect(card(page).getByRole("status")).toHaveText("Reading");
});
