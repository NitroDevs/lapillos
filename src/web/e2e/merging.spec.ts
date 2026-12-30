import { expect, test, type Page } from "@playwright/test";
import { chooseInTopic, openTopicMenu, turnTo } from "./card";

// Merging two Concepts that are one topic under two names. The scripted model writes the same Section for "Tell me more"
// and for the links a merge brought: "More about" the Concept.

const unique = () => `x${Date.now().toString(36)}`;
const card = (page: Page) => page.locator('article.card[aria-hidden="false"]');
const heading = (page: Page) =>
  card(page).getByRole("heading", { level: 1, exact: true });
const stonesNamed = (page: Page, concept: string) =>
  page.locator(".stone .name").getByText(concept, { exact: true });
const dialogFor = (page: Page, concept: string) =>
  page.getByRole("dialog", { name: `Merge “${concept}” with another` });

async function startJourney(page: Page, concept: string) {
  await page.goto("/");
  await page.getByLabel("What are you curious about?").fill(concept);
  await page.getByRole("button", { name: "Explore", exact: true }).click();
  await expect(card(page).getByRole("status")).toHaveText("Reading");
}

/** Explores the first Related Topic beside the open card, and gives its name. */
async function exploreNext(page: Page) {
  const topic = page.locator(".face.topic").first();
  const name = (await topic.locator(".name").textContent())!;
  await topic.click();
  await expect(heading(page)).toHaveText(name);
  await expect(card(page).getByRole("status")).toHaveText("Reading");
  // Its own Related Topics have come too, so nothing is being written.
  await expect(
    card(page).getByRole("button", { name: "More topics" }),
  ).toBeEnabled();
  return name;
}

test("two Concepts are merged into the one the reader keeps, and the AI's part can be asked for again", async ({
  page,
}) => {
  const start = `Lava ${unique()}`;
  await startJourney(page, start);
  const goes = await exploreNext(page);
  const beyond = await exploreNext(page);
  await stonesNamed(page, goes).click();
  await expect(heading(page)).toHaveText(goes);

  // Leaving it changes nothing, and goes back to where it was asked for.
  await chooseInTopic(card(page), "Merge with another Concept…");
  const dialog = dialogFor(page, goes);
  await expect(dialog.getByRole("button", { name: "Merge" })).toBeDisabled();
  await page.keyboard.press("Escape");
  await expect(dialog).toHaveCount(0);
  await expect(
    card(page).getByRole("button", { name: "More for this Concept" }),
  ).toBeFocused();

  // It starts with the open one kept. The reader keeps the other.
  await chooseInTopic(card(page), "Merge with another Concept…");
  await dialog.getByLabel("The other one").selectOption({ label: start });
  await expect(dialog.getByRole("radio", { name: goes })).toBeChecked();
  await dialog.getByRole("radio", { name: start }).check();
  await expect(dialog).toContainText(`“${goes}” goes for good.`);
  // All of it shows on a window 720 high.
  expect(await dialog.evaluate((d) => d.scrollHeight - d.clientHeight)).toBe(0);
  await dialog.getByRole("radio", { name: /^Add a Section/ }).check();

  // The merge is done though the writing fails, and only the writing is asked for again.
  await page.route("**/tieTogether?*", (route) =>
    route.fulfill({ status: 502, json: { message: "The AI is away." } }),
  );
  await dialog.getByRole("button", { name: "Merge" }).click();
  await expect(dialog).toHaveCount(0);
  await expect(heading(page)).toHaveText(start);
  await expect(card(page).getByText(/^Also called/)).toContainText(goes);
  await expect(card(page).getByRole("alert")).toContainText(
    "The Concepts are merged, but the AI’s writing failed. The AI is away.",
  );
  await expect(
    card(page).getByText(`“${goes}” is merged into this Concept.`),
  ).toBeVisible();
  await expect(card(page).locator('[role="tabpanel"]:visible')).toBeFocused();
  await expect(stonesNamed(page, goes)).toHaveCount(0);
  await expect(stonesNamed(page, beyond)).toHaveCount(1);
  // Both texts, the second headed by the name of the one it was about.
  await expect(card(page).getByRole("heading", { name: goes })).toBeVisible();
  const added = card(page).getByRole("heading", {
    name: `More about ${start}`,
  });
  await expect(added).toHaveCount(0);

  await page.unroute("**/tieTogether?*");
  const asked = page.waitForRequest("**/tieTogether?*");
  await card(page)
    .getByRole("button", { name: "Add the Section again" })
    .click();
  expect(new URL((await asked).url()).searchParams.get("joined")).toMatch(
    /^c\d+$/,
  );
  await expect(added).toBeVisible();
  await expect(card(page).getByRole("alert")).toHaveCount(0);

  await page.reload();
  await expect(heading(page)).toHaveText(start);
  await expect(added).toBeVisible();
  await expect(stonesNamed(page, goes)).toHaveCount(0);
});

test("a suggestion left with the name of a merged topic opens the one that was kept", async ({
  page,
}) => {
  const start = `Lava ${unique()}`;
  await startJourney(page, start);
  await exploreNext(page);
  const address = `/api/journeys/${/c?journeys?\/([0-9a-f-]{36})/.exec(page.url())![1]}`;
  interface Found {
    id: string;
    name: string;
    parentId: string | null;
    status: string;
  }
  const { rootId, concepts } = (await (
    await page.request.get(address)
  ).json()) as { rootId: string; concepts: Found[] };
  // Both explored Concepts suggest it. One is explored and merged into the start, and the other is left.
  const left = concepts.find(
    (c) =>
      c.status === "Unexplored" &&
      c.parentId !== rootId &&
      concepts.some((o) => o.parentId === rootId && o.name === c.name),
  )!;
  const goes = concepts.find(
    (c) => c.parentId === rootId && c.name === left.name,
  )!;
  const stone = (id: string) =>
    page.locator(`.react-flow__node[data-id="${id}"]`);
  await page.getByRole("button", { name: "Whole map", exact: true }).click();
  await stone(goes.id).locator(".name").first().click();
  await expect(heading(page)).toHaveText(goes.name);
  await expect(
    card(page).getByRole("button", { name: "More topics" }),
  ).toBeEnabled();
  await chooseInTopic(card(page), "Merge with another Concept…");
  const dialog = dialogFor(page, goes.name);
  await dialog.getByLabel("The other one").selectOption({ label: start });
  await dialog.getByRole("radio", { name: start }).check();
  await dialog.getByRole("radio", { name: /^Keep both texts/ }).check();
  await dialog.getByRole("button", { name: "Merge" }).click();
  await expect(heading(page)).toHaveText(start);

  await page.evaluate(() => (document.body.dataset.same = "page"));
  await page.getByRole("button", { name: "Whole map", exact: true }).click();
  // Its suggestions show beside the one that offered them.
  await stone(left.parentId!).locator(".name").first().click();
  await stone(left.id).locator(".name").first().click();
  await expect(heading(page)).toHaveText(start);
  await expect(stone(left.id)).toHaveCount(0);
  // It is followed on the map as it is, without loading the page again.
  expect(await page.evaluate(() => document.body.dataset.same)).toBe("page");
});

test("a suggestion with a merged name explores the kept topic, when an import left that without its text", async ({
  page,
}) => {
  await startJourney(page, `Lava ${unique()}`);
  // Its Related Topics come a moment after its text, and the file is to have them.
  await expect(
    card(page).getByRole("button", { name: "More topics" }),
  ).toBeEnabled();
  const from = /journeys?\/([0-9a-f-]{36})/.exec(page.url())![1];
  const file = (await (
    await page.request.get(`/api/journeys/${from}/export`)
  ).json()) as {
    concepts: { name: string; status: string; mergedNames?: string[] }[];
  };
  const [kept, left] = file.concepts.filter((c) => c.status === "Unexplored");
  left.name = `Glass ${unique()}`;
  kept.mergedNames = [left.name];
  const imported = await page.request.post("/api/journeys/import", {
    data: file,
  });
  expect(imported.ok()).toBe(true);
  await page.goto(
    `/journeys/${((await imported.json()) as { id: string }).id}`,
  );

  await page.evaluate(() => (document.body.dataset.same = "page"));
  await stonesNamed(page, left.name).click();
  await expect(heading(page)).toHaveText(kept.name);
  await expect(card(page).getByRole("status")).toHaveText("Reading");
  await expect(stonesNamed(page, left.name)).toHaveCount(0);
  expect(await page.evaluate(() => document.body.dataset.same)).toBe("page");
});

test("the start is merged away, and a page already open follows", async ({
  page,
  context,
}) => {
  const start = `Magma ${unique()}`;
  await startJourney(page, start);
  const kept = await exploreNext(page);

  // Another page stays at the start, which is about to go.
  const other = await context.newPage();
  await other.goto(page.url());
  await expect(heading(other)).toHaveText(kept);
  await stonesNamed(other, start).click();
  await expect(heading(other)).toHaveText(start);
  // With something half said in the Chat there, which stays.
  await card(other).getByRole("button", { name: "Chat" }).click();
  const chat = other.getByRole("complementary", { name: /Chat/ });
  await chat.getByRole("textbox").fill("Half a thought");

  await chooseInTopic(card(page), "Merge with another Concept…");
  const dialog = dialogFor(page, kept);
  await dialog.getByLabel("The other one").selectOption({ label: start });
  await expect(dialog).toContainText("It becomes the journey’s start");
  await dialog.getByRole("radio", { name: /^Write it all afresh/ }).check();
  const asked = page.waitForRequest("**/refresh?joined=*");
  await dialog.getByRole("button", { name: "Merge" }).click();
  // Sent even when it is joined to nothing new, as then the two texts are still to be made one.
  await asked;
  await expect(heading(page)).toHaveText(kept);
  await expect(card(page)).toContainText(
    `${kept} is written afresh here by the scripted model`,
  );
  await expect(
    card(page).getByRole("button", { name: "An earlier version" }),
  ).toBeVisible();
  await expect(page).toHaveTitle(`${kept} · Lapillos`);
  // It is the start now, which goes only with the journey.
  await openTopicMenu(card(page));
  await expect(card(page).getByRole("button", { name: "Delete…" })).toHaveCount(
    0,
  );
  await page.keyboard.press("Escape");

  await other.bringToFront();
  await expect(heading(other)).toHaveText(kept, { timeout: 20_000 });
  await expect(stonesNamed(other, start)).toHaveCount(0);
  await expect(card(other)).toBeInViewport({ ratio: 0.9 });
  await expect(chat.getByRole("textbox")).toHaveValue("Half a thought");
  await expect(other).toHaveTitle(`${kept} · Lapillos`);
  await turnTo(card(other), "Read");
  await expect(card(other)).toContainText(
    `${kept} is written afresh here by the scripted model`,
  );
});

test("a merge whose map or text can't be read again keeps what the reader chose", async ({
  page,
}) => {
  const start = `Lahar ${unique()}`;
  await startJourney(page, start);
  const goes = await exploreNext(page);
  await exploreNext(page);
  await stonesNamed(page, goes).click();
  await expect(heading(page)).toHaveText(goes);
  await chooseInTopic(card(page), "Merge with another Concept…");
  const dialog = dialogFor(page, goes);
  await dialog.getByLabel("The other one").selectOption({ label: start });
  await dialog.getByRole("radio", { name: start }).check();
  await dialog.getByRole("radio", { name: /^Add a Section/ }).check();

  const map = /\/api\/journeys\/[0-9a-f-]{36}$/;
  await page.route(map, (route) => route.abort());
  await page.route("**/sections", (route) => route.abort());
  await dialog.getByRole("button", { name: "Merge" }).click();
  await expect(dialog.getByRole("alert")).toContainText(
    "The two are merged, but the map couldn’t be loaded again.",
  );
  await page.unroute(map);
  await dialog.getByRole("button", { name: "Load the map again" }).click();
  await expect(dialog).toHaveCount(0);
  await expect(heading(page)).toHaveText(start);

  // Nothing is added to text that isn't the merged one.
  const again = card(page).getByRole("button", {
    name: "Add the Section again",
  });
  await expect(again).toBeVisible();
  await page.unroute("**/sections");

  // Refused, as when someone else is writing there: it can still be asked for.
  await page.route("**/tieTogether?*", (route) =>
    route.fulfill({ status: 409 }),
  );
  await again.click();
  await expect(card(page).getByRole("alert")).toContainText(
    "It can’t be written now.",
  );
  await page.unroute("**/tieTogether?*");
  await again.click();
  await expect(card(page).getByRole("heading", { name: goes })).toBeVisible();
  await expect(
    card(page).getByRole("heading", { name: `More about ${start}` }),
  ).toBeVisible();
});

test("a merge the server refuses says why, and one that joins nothing new adds no Section", async ({
  page,
}) => {
  const start = `Tuff ${unique()}`;
  await startJourney(page, start);
  const topic = (await page
    .locator(".face.topic")
    .first()
    .locator(".name")
    .textContent())!;

  await chooseInTopic(card(page), "Merge with another Concept…");
  const dialog = dialogFor(page, start);
  await dialog
    .getByLabel("The other one")
    .selectOption({ label: `${topic}, from ${start}` });
  await dialog.getByRole("radio", { name: /^Add a Section/ }).check();

  await page.route("**/merge", (route) =>
    route.fulfill({
      status: 409,
      json: { code: "conceptBusy", message: "One of these is being written." },
    }),
  );
  await dialog.getByRole("button", { name: "Merge" }).click();
  await expect(dialog.getByRole("alert")).toHaveText(
    "One of these is being written.",
  );
  await page.unroute("**/merge");

  await dialog.getByRole("button", { name: "Merge" }).click();
  await expect(dialog).toHaveCount(0);
  await expect(
    card(page).getByText(/there was no Section to add/),
  ).toBeVisible();
  await expect(stonesNamed(page, topic)).toHaveCount(0);
});
