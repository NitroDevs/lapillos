import { expect, test, type Locator, type Page } from "@playwright/test";

// Compact stacks long runs of Concepts downward. The scripted model writes the journey (see playwright.config.ts), and
// a copy of its file is given a long run, as exploring one after another would.

const unique = () => `x${Date.now().toString(36)}`;
const card = (page: Page) => page.locator('article.card[aria-hidden="false"]');
const stone = (page: Page, name: string) =>
  page.locator("button.pebble").filter({ hasText: name });
const middle = async (at: Locator) => {
  const { x, y, width, height } = (await at.boundingBox())!;
  return { x: x + width / 2, y: y + height / 2, width };
};

const RUN = ["Philadelphia", "Big", "League", "Turner", "Burbs"];

/** Opens a journey with a run of five Concepts on one side, and one Concept on the other. */
async function openLongRun(page: Page) {
  const root = `Hanks ${unique()}`;
  await page.goto("/");
  await page.getByLabel("What are you curious about?").fill(root);
  await page.getByRole("button", { name: "Explore", exact: true }).click();
  await expect(card(page).getByRole("status")).toHaveText("Reading");
  // Its Related Topics come a moment after its text, and the file is to have them.
  await expect(
    card(page).getByRole("button", { name: "More topics" }),
  ).toBeEnabled();
  const id = /\/journeys\/([\w-]+)/.exec(page.url())![1];
  // Nothing to stack yet.
  await page.getByRole("button", { name: /^(Whole map|Map)$/ }).click();
  const options = page.locator(".toolbar label");
  await expect(options.filter({ hasText: /^Age/ })).toHaveCount(1);
  await expect(options.filter({ hasText: "Compact" })).toHaveCount(0);

  const file = await (
    await page.request.get(`/api/journeys/${id}/export`)
  ).json();
  const start = file.concepts.find((c: any) => c.parentId === null);
  const topic = file.concepts.find((c: any) => c.status === "Unexplored");
  const explored = (name: string, parentId: string, side: number) => ({
    ...start,
    id: `c9${file.concepts.length}`,
    name,
    parentId,
    side,
    origin: topic.origin,
    why: topic.why,
    suggestedAt: topic.suggestedAt,
  });
  file.concepts = [start];
  let from = start.id;
  for (const name of RUN) {
    file.concepts.push(explored(name, from, 1));
    from = file.concepts.at(-1).id;
  }
  file.concepts.push(explored("Splash", start.id, -1));
  file.concepts.push({
    ...topic,
    id: "c999",
    name: "Tim Allen",
    parentId: from,
    side: 1,
  });
  await page.goto("/journeys");
  await page.getByLabel("Import journey").setInputFiles({
    name: "run.json",
    mimeType: "application/json",
    buffer: Buffer.from(JSON.stringify(file)),
  });
  await expect(card(page)).toBeVisible();
  await expect(page).not.toHaveURL(new RegExp(id));
  await page.getByRole("button", { name: /^(Whole map|Map)$/ }).click();
  await expect(card(page)).toHaveCount(0);
}

test("Compact stacks a long run downward, is remembered, and puts it back", async ({
  page,
}) => {
  await page.emulateMedia({ reducedMotion: "reduce" });
  await openLongRun(page);
  const compact = page.getByRole("checkbox", { name: "Compact" });
  await expect(compact).not.toBeChecked();
  const first = stone(page, RUN[0]);
  const last = stone(page, RUN.at(-1)!);
  const across = async () => (await middle(last)).x - (await middle(first)).x;
  await expect.poll(across).toBeGreaterThan(300);
  const { width } = await middle(first);
  await page.screenshot({ path: test.info().outputPath("wide.png") });

  await compact.check();
  await expect.poll(across).toBeLessThan(5);
  const places = await Promise.all(RUN.map((n) => middle(stone(page, n))));
  for (const [i, p] of places.slice(1).entries())
    expect(p.y).toBeGreaterThan(places[i].y);
  // The whole map is shown again, larger than it was.
  expect(places[0].width).toBeGreaterThan(width * 1.1);
  await page.screenshot({ path: test.info().outputPath("compact.png") });

  // Up and down go along the stack, though Splash and the Start are near.
  await first.focus();
  for (const name of RUN.slice(1)) {
    await page.keyboard.press("ArrowDown");
    await expect(stone(page, name)).toBeFocused();
  }
  await page.keyboard.press("ArrowUp");
  await expect(stone(page, RUN[3])).toBeFocused();

  // Reading one in the stack keeps the others above and below it.
  await page.keyboard.press("Enter");
  await expect(card(page)).toBeVisible();
  const text = (await card(page).boundingBox())!;
  await expect
    .poll(async () => (await middle(stone(page, RUN[2]))).y)
    .toBeLessThan(text.y);
  await expect
    .poll(async () => (await middle(last)).y)
    .toBeGreaterThan(text.y + text.height);
  await page.screenshot({ path: test.info().outputPath("reading.png") });

  await page.reload();
  await expect(compact).toBeChecked();
  await page.getByRole("button", { name: /^(Whole map|Map)$/ }).click();
  await expect.poll(across).toBeLessThan(5);
  await compact.uncheck();
  await expect.poll(across).toBeGreaterThan(300);
});

test.describe("on a phone", () => {
  test.use({ viewport: { width: 390, height: 844 } });
  test("Compact is among the map's options", async ({ page }) => {
    await page.emulateMedia({ reducedMotion: "reduce" });
    await openLongRun(page);
    const options = page.getByRole("button", { name: /^Map options/ });
    await options.click();
    const compact = page.getByRole("checkbox", { name: "Compact" });
    // The arrows are the options' own, not the map's.
    await compact.focus();
    await page.keyboard.press("ArrowRight");
    await expect(compact).toBeFocused();
    await compact.check();
    await expect(compact).toBeHidden();
    await expect(options).toHaveAccessibleName("Map options, with Compact on");
    await page.screenshot({ path: test.info().outputPath("phone.png") });

    // On its side, where they don't all fit, they scroll.
    await page.setViewportSize({ width: 667, height: 240 });
    await options.click();
    const replay = page.getByRole("button", { name: "Replay" });
    await replay.scrollIntoViewIfNeeded();
    expect((await replay.boundingBox())!.y).toBeGreaterThanOrEqual(0);
    await page.screenshot({ path: test.info().outputPath("side.png") });
  });
});
