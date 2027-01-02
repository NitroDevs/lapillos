import { readFile } from "node:fs/promises";
import { expect, test, type Page } from "@playwright/test";
import { turnTo } from "./card";
import { serverUrl } from "./ports";

// The server runs with the scripted model (see playwright.config.ts): every Concept gets the same few sentences,
// which start with its name, and its Related Topics come from a fixed list that starts Obsidian, Pumice, Tephra.
// Wikipedia is scripted too: it gives two passages for any Concept, and the scripted model cites the first, along
// with a number nobody issued, which the server takes out.
// The Zotero library is scripted as well: one made-up paper with an abstract and a part of its text.

/** A word no other test uses, so that names and searches stay apart within one database. */
const unique = () => `x${Date.now().toString(36)}`;

/** The card of the open Concept: the one text a reader can see. */
const card = (page: Page) => page.locator('article.card[aria-hidden="false"]');

async function expectReading(page: Page, concept: string) {
  await expect(card(page).getByRole("heading", { level: 1 })).toHaveText(
    concept,
  );
  await expect(card(page).getByRole("status")).toHaveText("Reading");
  await expect(card(page)).toContainText(
    `${concept} is explained here by the scripted model`,
  );
}

/** Starts a Knowledge Journey from the start page and waits until its first Concept is written. */
async function startJourney(
  page: Page,
  concept: string,
  { useWikipedia = false, useZotero = false } = {},
) {
  await page.goto("/");
  await page.getByLabel("What are you curious about?").fill(concept);
  await expect(page.getByLabel(/^Use Wikipedia/)).not.toBeChecked();
  await expect(page.getByLabel(/^Use my Zotero library/)).not.toBeChecked();
  await page.locator(".source-picker summary").click();
  if (useWikipedia) await page.getByLabel(/^Use Wikipedia/).check();
  if (useZotero) await page.getByLabel(/^Use my Zotero library/).check();
  await page.getByRole("button", { name: "Explore", exact: true }).click();
  await expectReading(page, concept);
}

const MODEL_ONLY =
  "Source: Model. Written by AI and not checked against references.";

const journeyIdIn = (url: string) => /\/journeys\/([\w-]+)/.exec(url)![1];

test("the choice of Wikipedia is kept for the next journey", async ({
  page,
}) => {
  await page.goto("/");
  await page.locator(".source-picker summary").click();
  await page.getByLabel(/^Use Wikipedia/).check();
  await page.reload();
  await page.locator(".source-picker summary").click();
  await expect(page.getByLabel(/^Use Wikipedia/)).toBeChecked();
  await page.getByLabel(/^Use Wikipedia/).uncheck();
  await page.reload();
  await expect(page.getByLabel(/^Use Wikipedia/)).not.toBeChecked();
});

/** A one-pixel PNG: the scripted model names every Picture Pumice, whatever it shows. */
const PIXEL = Buffer.from(
  "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==",
  "base64",
);

test("plan from a picture and a goal without retaining the image in the plan", async ({
  page,
}) => {
  await page.goto("/");
  await page.getByRole("button", { name: /Plan a journey/ }).click();
  await page
    .locator('input[type="file"]')
    .setInputFiles({ name: "scene.png", mimeType: "image/png", buffer: PIXEL });
  await page
    .getByLabel("What do you want this journey to help you understand?")
    .fill("Identify the visible features");
  const result = page.waitForResponse((r) =>
    r.url().endsWith("/api/journeys/plan"),
  );
  await page.getByRole("button", { name: "Preview plan" }).click();
  const plan = await (await result).json();
  expect(plan.request.picture).toBeFalsy();
  await expect(page.getByRole("dialog", { name: "Pumice" })).toBeVisible();
  await page.getByText("Edit settings").click();
  await page.getByRole("button", { name: "Remove the picture" }).click();
  await expect(page.getByText("Return to preview")).toHaveCount(0);
  await expect(
    page.getByRole("button", { name: "Preview plan" }),
  ).toBeDisabled();
});

for (const keep of [true, false]) {
  test(`picture planning records the starting method with retention ${keep}`, async ({
    page,
  }) => {
    await page.goto("/");
    await page.getByRole("button", { name: /Plan a journey/ }).click();
    await page.locator('input[type="file"]').setInputFiles({
      name: "scene.png",
      mimeType: "image/png",
      buffer: PIXEL,
    });
    await page.getByLabel(/Keep this picture/).setChecked(keep);
    await page
      .getByLabel("What do you want this journey to help you understand?")
      .fill("Identify the visible features");
    await page.getByRole("button", { name: "Preview plan" }).click();
    const created = page.waitForResponse((r) =>
      r.url().endsWith("/api/journeys/planned"),
    );
    await page
      .getByRole("button", { name: "Create and write journey" })
      .click();
    const response = await created;
    expect(response.request().postDataJSON().request.picture).toBeFalsy();
    const { id } = await response.json();
    const overview = await page.request.get(
      `/api/journeys/${id}/overview?timeZone=UTC`,
    );
    expect((await overview.json()).setup.began.from).toBe("picture");
    await page.getByRole("button", { name: "Open journey" }).click();
    expect(
      await (await page.request.get(`/api/journeys/${id}/assets`)).json(),
    ).toHaveLength(keep ? 1 : 0);
  });
}

for (const planning of [true, false]) {
  test(`keep a starting picture when ${planning ? "planning" : "exploring"}`, async ({
    page,
  }) => {
    await page.goto("/");
    if (planning)
      await page.getByRole("button", { name: /Plan a journey/ }).click();
    await page.locator('input[type="file"]').setInputFiles({
      name: "scene.png",
      mimeType: "image/png",
      buffer: PIXEL,
    });
    const keep = page.getByLabel(/Keep this picture/);
    await expect(keep).not.toBeChecked();
    await keep.check();
    const added = page.waitForResponse(
      (r) => r.request().method() === "POST" && r.url().endsWith("/assets"),
    );
    if (planning) {
      await page
        .getByLabel("What do you want this journey to help you understand?")
        .fill("Identify the visible features");
      await page.getByRole("button", { name: "Preview plan" }).click();
      await page
        .getByRole("button", { name: "Create and write journey" })
        .click();
    } else {
      await page.getByRole("button", { name: "Explore", exact: true }).click();
    }
    expect(await (await added).json()).toMatchObject({
      kind: "Image",
      concepts: [{ name: "Pumice" }],
    });
    if (planning)
      await page.getByRole("button", { name: "Open journey" }).click();
    await expect(
      page.getByRole("button", { name: "View Starting picture in Assets" }),
    ).toBeVisible();
  });
}

test("a picture, with a question about it, starts a journey at the Concept the AI names", async ({
  page,
}) => {
  await page.goto("/");
  await page.locator('input[type="file"]').setInputFiles({
    name: "flower.png",
    mimeType: "image/png",
    buffer: PIXEL,
  });
  await expect(
    page.getByRole("img", { name: "Your picture, flower.png" }),
  ).toBeVisible();
  const field = page.getByLabel("What are you curious about?");
  await expect(field).toHaveAttribute(
    "placeholder",
    "Ask about it, or just Explore",
  );
  await field.fill("What flower is this?");

  const sent = page.waitForRequest(
    (r) =>
      r.method() === "POST" && new URL(r.url()).pathname === "/api/journeys",
  );
  await page.getByRole("button", { name: "Explore", exact: true }).click();
  const body = (await sent).postDataJSON();
  expect([body.concept, body.picture.mediaType]).toEqual([
    "What flower is this?",
    "image/jpeg",
  ]);
  await expectReading(page, "Pumice");
  const assets = await page.request.get(
    `/api/journeys/${journeyIdIn(page.url())}/assets`,
  );
  expect(await assets.json()).toEqual([]);
});

test("a picture can be taken away again, and the name typed is what starts the journey", async ({
  page,
}) => {
  await page.goto("/");
  await page.locator('input[type="file"]').setInputFiles({
    name: "flower.png",
    mimeType: "image/png",
    buffer: PIXEL,
  });
  await page.getByRole("button", { name: "Remove the picture" }).click();
  await expect(page.getByRole("img", { name: /^Your picture/ })).toHaveCount(0);
  await expect(
    page.getByRole("button", { name: "Explore", exact: true }),
  ).toBeDisabled();
  await expect(page.getByLabel("What are you curious about?")).toHaveAttribute(
    "placeholder",
    "Name a concept",
  );
});

test("a search result opens its journey at the Concept found", async ({
  page,
}) => {
  const root = `Volcano ${unique()}`;
  await startJourney(page, root);
  const journeyId = journeyIdIn(page.url());

  await page.getByRole("button", { name: /^Obsidian/ }).click();
  await expectReading(page, "Obsidian");

  await page.getByRole("link", { name: "Lapillos: all journeys" }).click();
  await page.getByLabel("Search your journeys").fill("obsid");
  const found = page
    .getByRole("list", { name: "Concepts found" })
    .getByRole("link")
    .filter({ hasText: root });
  await expect(found).toHaveCount(1);
  await expect(found.locator("strong")).toHaveText("Obsidian");
  await expect(found.locator("mark")).toHaveText(["Obsidian"]);
  await page.screenshot({ path: test.info().outputPath("search-results.png") });

  await found.click();

  await expectReading(page, "Obsidian");
  await expect(page).toHaveURL(`/journeys/${journeyId}`);
  await page.screenshot({
    path: test.info().outputPath("opened-at-concept.png"),
  });
});

test("searching for a word nobody explored says so", async ({ page }) => {
  await startJourney(page, `Volcano ${unique()}`);
  await expect(card(page).locator(".source")).toHaveText(MODEL_ONLY);
  await expect(card(page).locator(".written")).toHaveText(
    /^Written on \w+ \d+, \d{4} by Scripted · scripted\.$/,
  );
  await expect(
    card(page).getByRole("button", { name: /^Wikipedia passage/ }),
  ).toHaveCount(0);
  await page.getByRole("link", { name: "Lapillos: all journeys" }).click();

  await page.getByLabel("Search your journeys").fill("zeolite");

  await expect(
    page.getByText("No explored concept mentions “zeolite”."),
  ).toBeVisible();
});

test("a journey is deleted for good only after confirming", async ({
  page,
  request,
}) => {
  const root = `Cinder cone ${unique()}`;
  await startJourney(page, root);
  const journeyId = journeyIdIn(page.url());
  // It's in the journey's menu, which closes once something in it is chosen.
  const deleteJourney = {
    click: async () => {
      await page
        .locator(".masthead")
        .getByRole("button", { name: "Journey", exact: true })
        .click();
      await page
        .locator(".masthead")
        .getByRole("button", { name: "Delete journey…" })
        .click();
    },
  };
  const dialog = page.getByRole("dialog", {
    name: `Delete “${root}” for good?`,
  });

  await deleteJourney.click();
  await expect(dialog).toContainText("Its one explored concept goes with it");
  await page.screenshot({ path: test.info().outputPath("delete-dialog.png") });
  await dialog.getByRole("button", { name: "Keep it" }).click();
  await expect(dialog).toBeHidden();
  await expectReading(page, root);

  // Escape keeps it too.
  await deleteJourney.click();
  await expect(dialog).toBeVisible();
  await page.keyboard.press("Escape");
  await expect(dialog).toBeHidden();
  expect((await request.get(`/api/journeys/${journeyId}`)).status()).toBe(200);

  await deleteJourney.click();
  await dialog.getByRole("button", { name: "Delete journey" }).click();

  await expect(page).toHaveURL("/journeys");
  await expect(page.getByLabel("Search your journeys")).toBeVisible();
  await expect(page.getByRole("link", { name: root })).toHaveCount(0);
  expect((await request.get(`/api/journeys/${journeyId}`)).status()).toBe(404);
  expect(
    await (
      await request.get(
        `/api/search?q=${encodeURIComponent(root.split(" ").at(-1)!)}`,
      )
    ).json(),
  ).toEqual([]);
  await page.screenshot({ path: test.info().outputPath("after-delete.png") });

  // Back does not return to the journey that is gone.
  await page.goBack();
  await expect(card(page)).toHaveCount(0);
});

test("a journey that uses the Zotero library cites its references by citation key, with no links", async ({
  page,
}) => {
  const root = `Ignimbrite ${unique()}`;
  await startJourney(page, root, { useZotero: true });

  await expect(card(page).locator(".source")).toHaveText(
    "Sources: a Zotero library (1 reference) and Model. Numbered sentences draw on the Zotero library. " +
      "The rest is AI knowledge, not checked.",
  );
  const citation = card(page).getByRole("button", { name: "Zotero passage 1" });
  const passage = card(page).getByRole("complementary", {
    name: "Zotero passage 1",
  });
  await citation.click();
  await expect(passage).toContainText(
    `A scripted paper on ${root}, Scripted, 2026, Abstract`,
  );
  await expect(passage).toContainText(`A scripted abstract about ${root}.`);
  await expect(passage.getByRole("link")).toHaveCount(0);
  await page.screenshot({ path: test.info().outputPath("zotero-passage.png") });
  await passage.getByRole("button", { name: "Close the note" }).click();

  await turnTo(card(page), "Sources");
  const sources = card(page).getByRole("region", { name: "Sources" });
  await expect(sources).toContainText(
    "Scripted, 2026, a Zotero library · scripted2026",
  );
  await expect(sources.getByRole("link")).toHaveCount(0);
  await expect(sources).toContainText("Quoted from a Zotero library.");
  await expect(sources).not.toContainText("Text from Wikipedia");

  // The choice is kept for the next journey, like Wikipedia's.
  await page.goto("/");
  await page.locator(".source-picker summary").click();
  await expect(page.getByLabel(/^Use my Zotero library/)).toBeChecked();
  await page.getByLabel(/^Use my Zotero library/).uncheck();
});

test("a journey that uses Wikipedia cites its passages, and shows the one chosen", async ({
  page,
}) => {
  const root = `Tephra ${unique()}`;
  await page.route("https://upload.wikimedia.org/**", (route) =>
    route.fulfill({
      contentType: "image/svg+xml",
      body: '<svg xmlns="http://www.w3.org/2000/svg" width="960" height="640"><rect width="960" height="640" fill="#c96"/></svg>',
    }),
  );
  await startJourney(page, root, { useWikipedia: true });

  const image = card(page).getByRole("img", {
    name: `The main image of Wikipedia's article ${root}`,
  });
  await expect(image).toBeVisible();
  await expect(card(page).getByRole("figure")).toHaveText(
    "Image by The scripted author, CC BY-SA 4.0",
  );
  await expect(card(page).getByRole("link", { name: "Image" })).toHaveAttribute(
    "href",
    "https://en.wikipedia.org/wiki/File%3AScripted.png",
  );
  await page.screenshot({ path: test.info().outputPath("picture.png") });

  await expect(card(page)).toContainText(
    "This sentence stands in for one drawn from Wikipedia.",
  );
  // The number the model made up never reaches the reader.
  await expect(card(page)).toContainText(
    "This one cites a passage that was never given.",
  );
  await expect(card(page)).not.toContainText("given.99");
  await expect(card(page).locator(".source")).toHaveText(
    "Sources: Wikipedia (1 article) and Model. Numbered sentences draw on Wikipedia. The rest is AI knowledge, not checked.",
  );

  const citation = card(page).getByRole("button", {
    name: "Wikipedia passage 1",
  });
  const passage = card(page).getByRole("complementary", {
    name: "Wikipedia passage 1",
  });
  await citation.click();
  await expect(citation).toHaveAttribute("aria-expanded", "true");
  await expect(passage).toContainText(`${root}, Introduction`);
  await expect(passage).toContainText(
    `A scripted passage that introduces ${root}.`,
  );
  await expect(
    passage.getByRole("link", { name: "Open on Wikipedia" }),
  ).toHaveAttribute("href", "https://en.wikipedia.org/w/index.php?oldid=1");
  await page.screenshot({
    path: test.info().outputPath("wikipedia-passage.png"),
  });
  await passage.getByRole("button", { name: "Close the note" }).click();
  await expect(passage).toHaveCount(0);

  // Every article cited is listed in the Sources tab, with its address.
  await turnTo(card(page), "Sources");
  const sources = card(page).getByRole("region", { name: "Sources" });
  await expect(sources.getByRole("link").first()).toContainText(
    "en.wikipedia.org/",
  );
  await sources.locator("summary").click();
  await expect(sources.locator("blockquote")).toContainText(
    `A scripted passage that introduces ${root}.`,
  );

  // What was cited is saved with the text.
  await page.reload();
  await expectReading(page, root);
  await citation.click();
  await expect(passage).toContainText(
    `A scripted passage that introduces ${root}.`,
  );

  // More text reads Wikipedia again, and its numbers run on.
  await card(page).getByRole("button", { name: "Tell me more" }).click();
  await expect(card(page)).toContainText(`More about ${root}`);
  await expect(
    card(page).getByRole("button", { name: "Wikipedia passage 2" }),
  ).toBeVisible();
  await expect(card(page).locator(".source")).toContainText(
    "Sources: Wikipedia (1 article) and Model.",
  );
});

test("a question is answered in the text, and its answer becomes a topic", async ({
  page,
}) => {
  const root = `Fumarole ${unique()}`;
  await startJourney(page, root);
  const box = card(page).getByRole("textbox", {
    name: "Ask a question about this",
  });

  // These letters are shortcuts on the map, but not in the box.
  await box.pressSequentially("if fcf?");
  await expect(box).toHaveValue("if fcf?");
  await page.keyboard.press("Escape");
  await expectReading(page, root);

  await box.fill("Why does it smell?");
  await box.press("Enter");
  const answer = card(page).locator(".text > section").last();
  await expect(
    answer.getByRole("heading", { name: "Why does it smell?" }),
  ).toBeInViewport();
  await expect(answer).toContainText(
    "The scripted model answers every question",
  );
  await expect(box).toHaveValue("");
  await page.screenshot({ path: test.info().outputPath("answer.png") });

  await answer
    .getByRole("button", { name: "Explore this as its own topic" })
    .click();
  await expect(card(page).getByRole("heading", { level: 1 })).not.toHaveText(
    root,
  );
  await expect(card(page).getByRole("status")).toHaveText("Reading");
  // Its Related Topics come a moment after its text, and are counted below.
  await expect(
    card(page).getByRole("button", { name: "More topics" }),
  ).toBeEnabled();
  const topic = await card(page).getByRole("heading", { level: 1 }).innerText();

  // From now on the answer leads to that topic, after a reload too, and never to another.
  await page.getByRole("button", { name: `Back to ${root}` }).click();
  await expect(
    answer.getByRole("button", { name: `Go to ${topic}` }),
  ).toBeVisible();
  const count = async () =>
    (
      await (
        await page.request.get(`/api/journeys/${journeyIdIn(page.url())}`)
      ).json()
    ).concepts.length;
  const before = await count();
  // Going back counts as a visit, so the journey opens here again.
  await page.reload();
  await expectReading(page, root);
  await answer.getByRole("button", { name: `Go to ${topic}` }).click();
  await expectReading(page, topic);
  expect(await count()).toBe(before);
});

test("highlighted words become a topic, and Escape lets go of them", async ({
  page,
}) => {
  const root = `Lahar ${unique()}`;
  await startJourney(page, root, { useWikipedia: true });
  /** Selects from one piece of text to the end of another, as a drag would leave it. */
  const select = (from: string, to: string) =>
    card(page)
      .locator(".text > section")
      .first()
      .evaluate(
        (section, [from, to]) => {
          const walker = document.createTreeWalker(
            section,
            NodeFilter.SHOW_TEXT,
          );
          const range = document.createRange();
          let started = false;
          for (let node = walker.nextNode(); node; node = walker.nextNode()) {
            const at = node.textContent!.indexOf(from);
            if (!started && at >= 0) {
              range.setStart(node, at);
              started = true;
            }
            const end = node.textContent!.indexOf(to);
            if (started && end >= 0) {
              range.setEnd(node, end + to.length);
              break;
            }
          }
          getSelection()!.removeAllRanges();
          getSelection()!.addRange(range);
        },
        [from, to],
      );

  await select("the app can be tried", "the app can be tried");
  const offer = card(page).getByRole("button", { name: /^Explore “/ });
  await expect(offer).toBeVisible();
  await page.keyboard.press("Escape");
  await expect(offer).toHaveCount(0);
  await expectReading(page, root);

  // A citation's number between the words is not one of them.
  await select("Wikipedia.", "This one");
  await expect(offer).toHaveAccessibleName(
    "Explore “Wikipedia. This one” as its own topic",
  );

  // Ctrl-click explores it while the reader reads on.
  await select("AI provider", "AI provider");
  await expect(offer).toHaveAccessibleName(
    "Explore “AI provider” as its own topic",
  );
  await page.screenshot({ path: test.info().outputPath("highlight.png") });
  await offer.click({ modifiers: ["ControlOrMeta"] });
  await expect(
    page.locator("button.pebble", { hasText: "AI provider" }),
  ).toContainText("Ready to read");
  await expect(offer).toHaveCount(0);
  await expectReading(page, root);

  await select("fixed list", "fixed list");
  await offer.click();
  await expectReading(page, "fixed list");

  // The words stay marked, after a reload too, and lead to what they became.
  await page.getByRole("button", { name: `Back to ${root}` }).click();
  await expectReading(page, root);
  await page.reload();
  await expect(card(page).locator(".text mark")).toHaveText([
    "AI provider",
    "fixed list",
  ]);
  await page.screenshot({ path: test.info().outputPath("marked.png") });
  // Pressing on marked words can still select them. A wide name can wrap the text so that they start below what shows.
  const link = card(page).getByRole("link", { name: "fixed list" });
  await link.evaluate((e) => e.scrollIntoView({ block: "center" }));
  const marked = (await link.boundingBox())!;
  await page.mouse.move(marked.x + 2, marked.y + marked.height / 2);
  await page.mouse.down();
  await page.mouse.move(
    marked.x + marked.width - 2,
    marked.y + marked.height / 2,
    { steps: 5 },
  );
  await page.mouse.up();
  await expect(offer).toBeVisible();
  await page.keyboard.press("Escape");
  await card(page).getByRole("link", { name: "fixed list" }).click();
  await expectReading(page, "fixed list");
  await page.getByRole("button", { name: "Whole map", exact: true }).click();
  await expect(page.locator("button.pebble", { hasText: "Yours" })).toHaveCount(
    2,
  );

  // The export tells who thought of what, and where the reader went.
  const file = await (
    await page.request.get(`/api/journeys/${journeyIdIn(page.url())}/export`)
  ).json();
  const named = (id: string) =>
    file.concepts.find((c: { id: string }) => c.id === id).name;
  expect(
    file.visits.map((v: { conceptId: string }) => named(v.conceptId)),
  ).toEqual([root, "fixed list", root, "fixed list"]);
  expect(
    file.concepts.filter((c: { origin: string }) => c.origin === "Highlight"),
  ).toHaveLength(2);
});

test("a replay shows how the map grew, and any stone in it can be opened", async ({
  page,
}) => {
  const root = `Fumarole ${unique()}`;
  await startJourney(page, root);
  const pebble = (name: string) =>
    page.locator("button.pebble", { hasText: name });
  // One in the background, one to read, and back again.
  await page
    .getByRole("button", { name: /^Pumice/ })
    .click({ modifiers: ["ControlOrMeta"] });
  await expect(pebble("Pumice")).toContainText("Ready to read");
  await page
    .getByRole("button", { name: /^Obsidian/ })
    .first()
    .click();
  await expectReading(page, "Obsidian");
  await page.getByRole("button", { name: `Back to ${root}` }).click();
  await expectReading(page, root);
  await page.getByRole("button", { name: "Whole map", exact: true }).click();

  await page.getByRole("button", { name: "Replay" }).click();
  const replay = page.getByRole("region", { name: "Replay" });
  const slider = replay.getByRole("slider", { name: "Step" });
  await expect(replay).toContainText(`You started with ${root}`);
  await expect(page.locator(".stone")).toHaveCount(1);
  // It plays by itself to the end, and can then be moved by hand.
  await expect(replay).toContainText(`You went back to ${root}`, {
    timeout: 15_000,
  });
  await expect(replay).toContainText("step 4 of 4");
  await expect(replay.getByRole("button", { name: "Play" })).toBeVisible();
  await page.screenshot({ path: test.info().outputPath("replay.png") });
  await slider.fill("1");
  await expect(replay).toContainText(
    `Pumice joined in the background, suggested in ${root}`,
  );
  await expect(page.locator(".stone")).toHaveCount(2);
  await page.keyboard.press("ArrowRight");
  await expect(replay).toContainText(
    `You explored Obsidian, suggested in ${root}`,
  );
  await expect(page.locator(".stone")).toHaveCount(3);

  await page.keyboard.press("Escape");
  await expect(replay).toHaveCount(0);
  await page.getByRole("button", { name: "Replay" }).click();
  await pebble(root).click();
  await expectReading(page, root);
  await expect(replay).toHaveCount(0);
});

test("the library narrows by subject, keeps its place, and deletes", async ({
  page,
}) => {
  const root = `Maar ${unique()}`;
  await startJourney(page, root);
  await page.getByRole("link", { name: "Lapillos: all journeys" }).click();

  await page.getByRole("button", { name: /^Earth and space/ }).click();
  await page.getByLabel("Order").selectOption("By name");
  await expect(page).toHaveURL("/journeys?subject=EarthAndSpace&sort=Name");
  await page.screenshot({ path: test.info().outputPath("library.png") });
  await page.getByRole("link", { name: new RegExp(`^${root}`) }).click();
  await expectReading(page, root);
  await page.getByRole("link", { name: "Lapillos: all journeys" }).click();
  await expect(page).toHaveURL("/journeys?subject=EarthAndSpace&sort=Name");

  await page.getByRole("button", { name: `Delete ${root}` }).click();
  await page
    .getByRole("dialog")
    .getByRole("button", { name: "Delete journey" })
    .click();
  await expect(page.getByRole("dialog")).toBeHidden();
  await expect(page.getByRole("link", { name: root })).toHaveCount(0);

  await page.getByLabel("Last added to").selectOption("Over a year ago");
  await expect(page.getByText("No journeys here.")).toBeVisible();
  await page
    .getByRole("button", { name: "Look in all subjects and times" })
    .click();
  await expect(page).toHaveURL("/journeys?sort=Name");
});

test("the owner downloads the map as Markdown with source footnotes", async ({
  page,
}) => {
  const root = `Tephra ${unique()}`;
  await startJourney(page, root, { useWikipedia: true });
  await page.getByRole("button", { name: "Journey", exact: true }).click();
  const downloading = page.waitForEvent("download");
  await page.getByRole("link", { name: "Export as Markdown" }).click();
  const download = await downloading;
  expect(download.suggestedFilename()).toMatch(/\.md$/);
  const text = await readFile(await download.path(), "utf8");
  expect(text).toContain(`## ${root}`);
  expect(text).toContain("[^1]:");
  expect(text).toContain("en.wikipedia.org");
});

test("a journey is exported as one JSON file, with its text and the passages it cites", async ({
  page,
}) => {
  const root = `Tephra ${unique()}`;
  await startJourney(page, root, { useWikipedia: true });
  const journeyId = journeyIdIn(page.url());
  await page.getByRole("button", { name: /^Obsidian/ }).click();
  await expectReading(page, "Obsidian");

  const downloading = page.waitForEvent("download");
  await page
    .locator(".masthead")
    .getByRole("button", { name: "Journey", exact: true })
    .click();
  await page
    .locator(".masthead")
    .getByRole("link", { name: "Export journey" })
    .click();
  const download = await downloading;

  expect(download.suggestedFilename()).toMatch(
    new RegExp(
      `^lapillos-${root.toLowerCase().replace(" ", "-")}-\\d{4}-\\d{2}-\\d{2}\\.json$`,
    ),
  );
  const file = JSON.parse(await readFile(await download.path(), "utf8"));
  expect(file).toMatchObject({
    format: "lapillos-journey",
    version: 50,
    journey: {
      id: journeyId,
      name: root,
      subject: "EarthAndSpace",
      useWikipedia: true,
      useZotero: false,
      sources: ["wikipedia"],
    },
    crossLinks: [],
  });

  type Exported = {
    id: string;
    name: string;
    parentId: string | null;
    status: string;
    sections: any[];
  };
  const concept = (name: string): Exported =>
    file.concepts.find((c: Exported) => c.name === name);
  const tephra = concept(root);
  expect(tephra).toMatchObject({
    parentId: null,
    status: "Reading",
    summary: `A scripted summary of ${root}.`,
  });
  expect(tephra.sections).toHaveLength(1);
  expect(tephra.sections[0].text).toContain(
    `${root} is explained here by the scripted model`,
  );
  expect(tephra.sections[0].text).toContain(
    "This sentence stands in for one drawn from Wikipedia.[1]",
  );
  expect(tephra.sections[0]).toMatchObject({
    model: "scripted",
    wikipedia: "Cited",
    zotero: "Off",
    passages: [
      {
        number: 1,
        source: "wikipedia",
        title: root,
        heading: null,
        text: expect.stringContaining(
          `A scripted passage that introduces ${root}.`,
        ),
        revisionUrl: "https://en.wikipedia.org/w/index.php?oldid=1",
        link: "https://en.wikipedia.org/w/index.php?oldid=1",
        licence: "CC BY-SA 4.0",
      },
    ],
  });
  expect(concept("Obsidian")).toMatchObject({
    parentId: tephra.id,
    status: "Reading",
  });
  expect(concept("Obsidian").sections[0].text).toContain(
    "Obsidian is explained here by the scripted model",
  );
  // Related Topics nobody explored are in it too, without text.
  expect(concept("Pumice")).toMatchObject({
    parentId: tephra.id,
    status: "Unexplored",
    sections: [],
  });

  // Exporting leaves the journey open where it was.
  await expectReading(page, "Obsidian");
  await expect(page).toHaveURL(`/journeys/${journeyId}`);

  // Imported, as another reader would, it is a new journey that opens where reading stopped.
  await page.getByRole("link", { name: "Lapillos: all journeys" }).click();
  await page.getByLabel("Import journey").setInputFiles(await download.path());
  await expect(page).not.toHaveURL(/\/journeys(\?.*)?$/);
  await expect(page).not.toHaveURL(`/journeys/${journeyId}`);
  await expectReading(page, "Obsidian");
  // The library fades out as the journey opens, and only a library opened afresh lists the new journey.
  await expect(page.locator("main.library")).toHaveCount(0);
  await page.getByRole("link", { name: "Lapillos: all journeys" }).click();
  await expect(
    page.getByRole("link", { name: new RegExp(`^${root}`) }),
  ).toHaveCount(2);
});

test("a file that is not a journey is refused, and says why", async ({
  page,
}) => {
  await page.goto("/journeys");
  await page.getByLabel("Import journey").setInputFiles({
    name: "notes.json",
    mimeType: "application/json",
    buffer: Buffer.from('{ "hello": "world" }'),
  });
  await expect(page.getByRole("alert")).toHaveText(
    "This file isn't a journey exported from Lapillos.",
  );
  await expect(page).toHaveURL("/journeys");
});

test.describe("on a tablet", () => {
  test.use({
    viewport: { width: 1180, height: 820 },
    hasTouch: true,
    isMobile: true,
  });

  test("a Related Topic and highlighted words are explored for later", async ({
    page,
  }) => {
    const root = `Maar ${unique()}`;
    await startJourney(page, root);
    await page.getByRole("button", { name: "Explore Pumice for later" }).tap();
    await expect(
      page.locator("button.pebble", { hasText: "Pumice" }),
    ).toContainText("Ready to read");

    await card(page)
      .locator(".text > section p")
      .first()
      .evaluate((p) => getSelection()!.selectAllChildren(p));
    const later = card(page).getByRole("button", {
      name: "For later",
      exact: true,
    });
    await expect(later).toBeVisible();
    await page.screenshot({ path: test.info().outputPath("tablet-later.png") });
    await later.tap();
    await expect(later).toHaveCount(0);
    await expect(
      page.locator("button.pebble", { hasText: "Ready to read" }),
    ).toHaveCount(2);
    await expectReading(page, root);
  });
});

test.describe("on a phone", () => {
  test.use({
    viewport: { width: 375, height: 760 },
    hasTouch: true,
    isMobile: true,
  });

  test("what can be done with selected words fits, and a place is saved by a tap", async ({
    page,
  }) => {
    await startJourney(page, `Caldera ${unique()}`);
    await card(page)
      .locator(".text > section p")
      .first()
      .evaluate((p) => {
        const text = p.firstChild!;
        const range = document.createRange();
        range.setStart(text, text.textContent!.indexOf("explained"));
        range.setEnd(text, text.textContent!.indexOf("scripted model") + 14);
        getSelection()!.removeAllRanges();
        getSelection()!.addRange(range);
      });
    const words = "explained here by the scripted model";
    const explore = card(page).getByRole("button", {
      name: `Explore “${words}” as its own topic`,
    });
    const save = card(page).getByRole("button", {
      name: `Save “${words}” as a place`,
    });
    for (const button of [
      explore,
      card(page).getByRole("button", { name: "For later", exact: true }),
      save,
    ])
      await expect(button).toBeInViewport({ ratio: 1 });
    // Enough of it to tap, and to see what it is.
    expect((await explore.boundingBox())!.width).toBeGreaterThan(100);
    expect((await save.boundingBox())!.width).toBeGreaterThanOrEqual(44);
    await page.screenshot({ path: test.info().outputPath("phone-words.png") });
    await save.tap();
    await expect(
      page.getByLabel("Place, coordinates or Google Maps link"),
    ).toHaveValue(words);
  });
});

for (const [width, height] of [
  [1024, 700],
  [1280, 800],
])
  test(`the map stays in sight around an open Concept at ${width} by ${height}`, async ({
    page,
  }) => {
    await page.setViewportSize({ width, height });
    const root = `Crater ${unique()}`;
    await startJourney(page, root);
    await page.getByRole("button", { name: /^Obsidian/ }).click();
    await expectReading(page, "Obsidian");
    const parent = page.locator("button.pebble", { hasText: root });
    // Suggested from Obsidian, not from the root.
    const topic = page.locator("button.topic", { hasText: "Caldera" });
    const minimap = page.locator(".react-flow__minimap");
    await expect(minimap).toBeInViewport({ ratio: 1 });
    // Once the map has stopped moving, nearly all of each stone shows.
    await expect(parent).toBeInViewport({ ratio: 0.85 });
    await expect(topic).toBeInViewport({ ratio: 0.85 });
    await expect(async () => {
      const open = (await card(page).boundingBox())!;
      const small = (await minimap.boundingBox())!;
      const before = (await parent.boundingBox())!;
      const after = (await topic.boundingBox())!;
      const [left, right] =
        before.x < after.x ? [before, after] : [after, before];
      expect(open.x + open.width).toBeLessThan(small.x);
      expect(left.x + left.width).toBeLessThan(open.x);
      expect(right.x).toBeGreaterThan(open.x + open.width);
    }).toPass();
    await page.screenshot({ path: test.info().outputPath("beside.png") });
    if (width < 1280) return;
    // Beside the Chat too, the overview is clear of the card and the panel.
    await page.getByRole("button", { name: "Chat", exact: true }).click();
    await expect(async () => {
      const open = (await card(page).boundingBox())!;
      const small = (await minimap.boundingBox())!;
      const chat = (await page.locator(".chat").boundingBox())!;
      expect(open.x + open.width).toBeLessThanOrEqual(small.x);
      expect(small.x + small.width).toBeLessThanOrEqual(chat.x);
    }).toPass();
    await page.screenshot({ path: test.info().outputPath("chat.png") });
  });

test("Menu opens from the right on the start page, library and map", async ({
  page,
}) => {
  await page.setViewportSize({ width: 1280, height: 800 });
  const checkMenu = async () => {
    const button = page.getByRole("button", { name: "Menu", exact: true });
    await button.click();
    const list = page.getByRole("list", { name: "Menu" });
    await expect(list).toBeInViewport({ ratio: 1 });
    const trigger = (await button.boundingBox())!;
    const menu = (await list.boundingBox())!;
    expect(trigger.x + trigger.width).toBeGreaterThan(1200);
    expect(menu.x).toBeLessThan(trigger.x);
    await page.keyboard.press("Escape");
  };
  await page.goto("/");
  await checkMenu();
  await page.getByRole("link", { name: "Lapillos: all journeys" }).click();
  await expect(page.locator(".library")).toBeVisible();
  await checkMenu();
  await startJourney(page, `Basalt ${unique()}`);
  await checkMenu();
});

test.describe("on a phone", () => {
  test.use({
    viewport: { width: 390, height: 844 },
    hasTouch: true,
    isMobile: true,
  });

  test("the start heading clears the masthead on a short phone", async ({
    page,
  }) => {
    await page.setViewportSize({ width: 360, height: 640 });
    await page.goto("/");
    const header = (await page.locator(".start .masthead").boundingBox())!;
    const heading = (await page.locator(".start h1").boundingBox())!;
    expect(heading.y).toBeGreaterThanOrEqual(header.y + header.height);
    const field = page.getByLabel("What are you curious about?");
    await expect(field).not.toBeFocused();
    await page.locator('input[type="file"]').setInputFiles({
      name: "flower.png",
      mimeType: "image/png",
      buffer: PIXEL,
    });
    const preview = page.getByRole("img", { name: /^Your picture/ });
    await expect(preview).toBeVisible();
    const question = (await field.boundingBox())!;
    expect(question.width).toBeGreaterThan(260);
    expect(question.y + question.height).toBeLessThanOrEqual(
      (await preview.boundingBox())!.y,
    );
    await page.screenshot({ path: test.info().outputPath("phone-start.png") });
    await page.getByRole("button", { name: "Remove the picture" }).tap();
    await expect(preview).toHaveCount(0);
  });

  test("long stone titles fit when zoomed out", async ({ page }) => {
    const name = "Electromagnetism and the history of telecommunications";
    await startJourney(page, name);
    await page.keyboard.press("Escape");
    await expect(card(page)).toHaveCount(0);
    await page.addStyleTag({ content: ".stone { --zoom: 0.35 }" });
    const title = page.locator(".pebble .name", { hasText: name });
    await expect(title).toBeVisible();
    await expect
      .poll(() =>
        title.evaluate((el) => {
          const stone = el.closest(".stone")!.getBoundingClientRect();
          const text = document.createRange();
          text.selectNodeContents(el);
          const rect = text.getBoundingClientRect();
          return (
            rect.top > stone.top &&
            rect.bottom < stone.bottom &&
            rect.left > stone.left &&
            rect.right < stone.right
          );
        }),
      )
      .toBe(true);
  });

  test("the library narrows by subject", async ({ page }) => {
    const root = `Geyser ${unique()}`;
    await startJourney(page, root);
    await page.getByRole("link", { name: "Lapillos: all journeys" }).tap();

    const subject = page.getByRole("combobox", { name: /^Subject/ });
    await expect(
      subject.getByRole("option", { name: /^Earth and space \(\d+\)$/ }),
    ).toBeAttached();
    await subject.selectOption("EarthAndSpace");
    await expect(page).toHaveURL("/journeys?subject=EarthAndSpace");
    await expect(
      page.getByRole("link", { name: new RegExp(`^${root}`) }),
    ).toBeVisible();
    await page.screenshot({
      path: test.info().outputPath("phone-library.png"),
    });
    await subject.selectOption("");
    await expect(page).toHaveURL("/journeys");
  });

  test("a journey is read, followed and seen as a map", async ({ page }) => {
    const root = `Crater ${unique()}`;
    await startJourney(page, root, { useWikipedia: true });

    const expectOnScreen = async (what: ReturnType<typeof card>) =>
      expect
        .poll(async () => {
          const box = (await what.boundingBox())!;
          return (
            box.x >= 0 &&
            box.y >= 0 &&
            box.x + box.width <= 390 &&
            box.y + box.height <= 844
          );
        })
        .toBe(true);
    await expectOnScreen(card(page));
    await expectOnScreen(page.getByRole("navigation", { name: "Map" }));

    await card(page).getByRole("button", { name: "Wikipedia passage 1" }).tap();
    const note = card(page).getByRole("complementary", {
      name: "Wikipedia passage 1",
    });
    await expectOnScreen(note);
    await page.screenshot({ path: test.info().outputPath("phone-note.png") });
    await note.getByRole("button", { name: "Close the note" }).tap();

    // A finger scrolls the text, not the map.
    const text = card(page).locator(".text:not([hidden])");
    const before = (await card(page).boundingBox())!;
    const touch = await page.context().newCDPSession(page);
    await touch.send("Input.dispatchTouchEvent", {
      type: "touchStart",
      touchPoints: [{ x: 195, y: 600 }],
    });
    for (let y = 580; y >= 300; y -= 20) {
      await touch.send("Input.dispatchTouchEvent", {
        type: "touchMove",
        touchPoints: [{ x: 195, y }],
      });
    }
    // The finger rests before it lifts. Lifted at full speed from moves sent all at once, it left Chrome sending no
    // click for the next tap, however long the test waited (likely a fling of no real duration that the tap "stops").
    await page.waitForTimeout(300);
    await touch.send("Input.dispatchTouchEvent", {
      type: "touchMove",
      touchPoints: [{ x: 195, y: 300 }],
    });
    await touch.send("Input.dispatchTouchEvent", {
      type: "touchEnd",
      touchPoints: [],
    });
    await expect
      .poll(() => text.evaluate((e) => e.scrollTop))
      .toBeGreaterThan(50);
    expect(await card(page).boundingBox()).toEqual(before);

    // Without a Ctrl key, a button explores a Related Topic while the reader reads on.
    const related = card(page).getByRole("navigation", {
      name: "Related topics",
    });
    const later = related.getByRole("button", {
      name: "Explore Pumice for later",
    });
    const topic = related.getByRole("button", { name: /^Pumice/ });
    await later.scrollIntoViewIfNeeded();
    const bounds = (await topic.boundingBox())!;
    expect((await later.boundingBox())!.x).toBeCloseTo(
      bounds.x + bounds.width,
      0,
    );
    await page.screenshot({ path: test.info().outputPath("phone-topics.png") });
    await later.tap();
    await expect(
      related.getByRole("button", { name: /^Pumice/ }),
    ).toContainText("Ready to read");
    await expectReading(page, root);
    await page.screenshot({ path: test.info().outputPath("phone-later.png") });

    // There is no room for the Related Topics beside the card, so it lists them.
    await card(page)
      .getByRole("navigation", { name: "Related topics" })
      .getByRole("button", { name: /^Obsidian/ })
      .tap();
    await expectReading(page, "Obsidian");
    await expectOnScreen(card(page));
    await expect(page.locator(".stone + .for-later:visible")).toHaveCount(0);
    await page.screenshot({ path: test.info().outputPath("phone-topic.png") });

    await page.getByRole("button", { name: "Map", exact: true }).tap();
    await expect(card(page)).toHaveCount(0);
    const pebble = page.locator("button.pebble", { hasText: "Obsidian" });
    await expectOnScreen(pebble);
    await expectOnScreen(page.getByRole("navigation", { name: "Map" }));
    // One button holds the toolbar's options, and marks a map drawn by one of them.
    const options = page.getByRole("button", { name: /^Map options/ });
    const age = page.getByRole("checkbox", { name: "Age", exact: true });
    await expect(age).toBeHidden();
    await options.tap();
    for (const control of await page
      .locator(".toolbar :is(button, label)")
      .all()) {
      await expectOnScreen(control);
      expect(
        await control.evaluate((el) => el.scrollWidth <= el.clientWidth),
      ).toBe(true);
    }
    await page.screenshot({
      path: test.info().outputPath("phone-options.png"),
    });
    await page.keyboard.press("Escape");
    await expect(age).toBeHidden();
    await expect(options).toBeFocused();
    await options.tap();
    await age.check();
    await expect(age).toBeHidden();
    await expect(options).toHaveAccessibleName("Map options, with Age on");
    await expect(pebble.getByText("Explored just now")).toHaveCSS(
      "opacity",
      "1",
    );
    await page.screenshot({ path: test.info().outputPath("phone-map.png") });
    await pebble.tap();
    await expectReading(page, "Obsidian");

    // Chosen beside the text, it shows the map that it changes.
    await options.tap();
    await page.screenshot({
      path: test.info().outputPath("phone-reading-options.png"),
    });
    await age.uncheck();
    await expect(card(page)).toHaveCount(0);
    await expect(options).toHaveAccessibleName("Map options");
    await options.tap();
    await page.getByRole("button", { name: "Build a bridge" }).tap();
    await expect(age).toBeHidden();
    await expect(
      page.getByRole("complementary", { name: "Build a bridge" }),
    ).toBeVisible();
  });
});

test("the map's keyboard shortcuts are listed, and typing a question doesn't set them off", async ({
  page,
}) => {
  await startJourney(page, `Andesite ${unique()}`);
  const crossLinks = page.getByRole("checkbox", { name: /^Cross-links/ });
  await expect(crossLinks).toHaveAttribute("aria-keyshortcuts", "C");
  await expect(crossLinks).toBeChecked();

  // Letters, ? and Backspace typed in the question box stay there.
  const question = card(page).getByRole("textbox", {
    name: "Ask a question about this",
  });
  await question.click();
  await page.keyboard.type("Is a c? ");
  await page.keyboard.press("Backspace");
  await expect(question).toHaveValue("Is a c?");
  await expect(crossLinks).toBeChecked();
  await expect(page.getByRole("dialog")).toHaveCount(0);

  // On the map, ? lists them.
  await page.keyboard.press("Escape");
  await page.keyboard.press("?");
  const shortcuts = page.getByRole("dialog", { name: "Keyboard shortcuts" });
  await expect(
    shortcuts.getByRole("row", { name: /Show or hide Cross-links/ }),
  ).toContainText("C");
  // Keys typed while it's open are its own: C doesn't hide the Cross-links behind it.
  await page.keyboard.press("c");
  await expect(crossLinks).toBeChecked();
  await page.setViewportSize({ width: 360, height: 640 });
  const close = shortcuts.getByRole("button", { name: "Close dialog" });
  await shortcuts.evaluate((dialog) => dialog.scrollTo(0, dialog.scrollHeight));
  await expect(close).toBeInViewport({ ratio: 1 });
  const box = (await shortcuts.boundingBox())!;
  const control = (await close.boundingBox())!;
  expect(control.x + control.width).toBeGreaterThan(box.x + box.width - 32);
  expect(control.y).toBeLessThan(box.y + 32);
  await close.click();
  await page.setViewportSize({ width: 1280, height: 720 });
  await expect(shortcuts).toHaveCount(0);

  // And so does the Menu.
  await page.getByRole("button", { name: "Menu" }).click();
  await page.getByRole("button", { name: "Keyboard shortcuts" }).click();
  await expect(shortcuts).toBeVisible();
});

test("returning to a journey restores map focus until you open a Concept", async ({
  page,
}) => {
  const root = `Volcano ${unique()}`;
  await startJourney(page, root);
  await page.getByRole("button", { name: "Whole map", exact: true }).click();
  const topic = page.locator("button.topic", { hasText: "Obsidian" });
  await topic.focus();
  await expect(topic).toBeFocused();
  await page.reload();
  await expect(topic).toBeFocused();
  await expect(card(page)).toHaveCount(0);
  const box = (await topic.boundingBox())!;
  expect(
    Math.abs(box.x + box.width / 2 - page.viewportSize()!.width / 2),
  ).toBeLessThan(10);
  await page.keyboard.press("Enter");
  await expectReading(page, "Obsidian");
  await page.reload();
  await expectReading(page, "Obsidian");
});

test("a map bookmark survives reading elsewhere and Back resumes that reading", async ({
  page,
}) => {
  const root = `Volcano ${unique()}`;
  await startJourney(page, root);
  const rootId = await card(page)
    .locator(".text:not([hidden])")
    .getAttribute("data-stone");
  const siblings = await page
    .locator("button.topic")
    .evaluateAll((nodes) => nodes.map((n) => n.getAttribute("data-stone")));
  await page
    .getByRole("button", { name: /^Obsidian/ })
    .first()
    .click();
  await expectReading(page, "Obsidian");
  await page.getByRole("button", { name: "Whole map", exact: true }).click();
  const bookmark = await page
    .locator("button.topic")
    .evaluateAll(
      (nodes, ids) =>
        nodes
          .map((n) => n.getAttribute("data-stone"))
          .find((id) => !ids.includes(id)),
      siblings,
    );
  const restored = page.locator(`button.topic[data-stone="${bookmark}"]`);
  await restored.focus();
  await expect(restored).toBeFocused();
  // Return the server reading position to the root without changing this browser's map.
  const path = `/api/journeys/${journeyIdIn(page.url())}/last-read`;
  const result = await page.request.put(path, { data: { conceptId: rootId } });
  expect(result.ok()).toBe(true);
  const visits: string[] = [];
  page.on("request", (request) => {
    if (request.url().endsWith(path))
      visits.push(request.postDataJSON().conceptId);
  });
  await page.reload();
  await expect(restored).toBeFocused();
  await expect(restored).toHaveAttribute("tabindex", "0");
  expect(visits).toEqual([]);
  await page.keyboard.press("Backspace");
  await expectReading(page, root);
  await expect.poll(() => visits).toEqual([rootId]);
});

test.describe("Source pictures in the built app", () => {
  test.use({ baseURL: serverUrl });
  test.beforeEach(async ({ request }) => {
    const response = await request.get("/");
    test.skip(
      !response.headers()["content-type"]?.startsWith("text/html"),
      "The web app is not built.",
    );
  });
  for (const width of [1280, 375]) {
    test(`Source pictures reserve space at ${width}px`, async ({ page }) => {
      await page.setViewportSize({ width, height: 812 });
      const root = `Tephra ${unique()}`;
      const violations: string[] = [];
      page.on("console", (message) => {
        if (/content security policy/i.test(message.text()))
          violations.push(message.text());
      });
      const host = "https://upload.wikimedia.org/**";
      await page.route(host, (route) =>
        route.fulfill({ contentType: "image/png", body: PIXEL }),
      );
      await startJourney(page, root, { useWikipedia: true });
      const figure = card(page).locator("figure.picture");
      await expect(figure).toBeVisible();
      await page.unroute(host);
      for (const [w, h] of [
        [300, 900],
        [900, 300],
        [600, 600],
      ]) {
        await page.route(
          "**/concepts/*/sections",
          async (route) => {
            const response = await route.fetch();
            const sections = await response.json();
            Object.assign(sections[0].asset, { width: w, height: h });
            await route.fulfill({ response, json: sections });
          },
          { times: 1 },
        );
        let release!: () => void;
        const delayed = new Promise<void>((resolve) => {
          release = resolve;
        });
        await page.route(
          host,
          async (route) => {
            await delayed;
            await route.fulfill({
              contentType: "image/svg+xml",
              body: `<svg xmlns="http://www.w3.org/2000/svg" width="${w}" height="${h}"><rect width="100%" height="100%" fill="#b3cbbf"/><circle cx="50%" cy="50%" r="110" fill="#507961"/></svg>`,
            });
          },
          { times: 1 },
        );
        const response = await page.reload({ waitUntil: "domcontentloaded" });
        expect(response?.headers()["content-security-policy"]).toMatch(
          /img-src [^;]*upload\.wikimedia\.org/,
        );
        const img = figure.locator("img");
        await expect(img).toHaveAttribute("width", String(w));
        await page.evaluate(() => document.fonts.ready.then(() => true));
        await expect(page.locator("[data-leaving]")).toHaveCount(0);
        const before = await figure.boundingBox();
        release();
        await img.evaluate((el: HTMLImageElement) => el.decode());
        expect(violations).toEqual([]);
        expect(await figure.boundingBox()).toEqual(before);
        const box = (await img.boundingBox())!;
        expect(box.height).toBeLessThanOrEqual(width === 375 ? 184 : 240);
        expect(box.width / box.height).toBeCloseTo(w / h, 1);
        await expect(figure).toHaveText(
          "Image by The scripted author, CC BY-SA 4.0",
        );
        await card(page).screenshot({
          path: test.info().outputPath(`picture-${width}-${w}.png`),
        });
      }
    });
  }
});

test("the topic panel keeps its Sources and actions apart from the text, and can fill the window", async ({
  page,
}) => {
  const root = `Tephra ${unique()}`;
  await startJourney(page, root, { useWikipedia: true });
  const panel = card(page);
  const height = () => panel.evaluate((e) => (e as HTMLElement).offsetHeight);

  // From a Passage in Sources back to the sentence that cites it.
  await panel.getByRole("button", { name: "Wikipedia passage 1" }).click();
  await page.screenshot({ path: test.info().outputPath("read.png") });
  await panel.getByRole("button", { name: "Close the note" }).click();
  await turnTo(panel, "Sources");
  await panel.locator("summary").first().click();
  await expect(panel.getByRole("tab", { name: /^Sources/ })).toHaveAttribute(
    "aria-selected",
    "true",
  );
  await expect(panel.locator("details[open]")).toHaveCount(1);
  await page.screenshot({ path: test.info().outputPath("sources.png") });
  await panel.getByRole("button", { name: "Show in the text" }).click();
  await expect(
    panel.getByRole("button", { name: "Wikipedia passage 1" }),
  ).toBeFocused();

  // The arrow keys go between tabs, and Escape back to the text rather than to the map.
  await panel.getByRole("tab", { name: "Read" }).focus();
  await page.keyboard.press("ArrowRight");
  await expect(panel.getByRole("tab", { name: /^Sources/ })).toBeFocused();
  await page.keyboard.press("Escape");
  await expect(panel.getByRole("tab", { name: "Read" })).toHaveAttribute(
    "aria-selected",
    "true",
  );
  await expect(panel.locator(".text:visible")).toBeFocused();

  // A note left open on Read doesn't take the Escape meant for another tab.
  const note = panel.getByRole("button", { name: "Close the note" });
  await panel.getByRole("button", { name: "Wikipedia passage 1" }).click();
  await panel.getByRole("tab", { name: "Read" }).focus();
  await page.keyboard.press("ArrowRight");
  await expect(note).toBeHidden();
  await page.keyboard.press("Escape");
  await expect(note).toBeVisible();
  await page.keyboard.press("Escape");
  await expect(note).toHaveCount(0);

  // The menu's arrow keys go between its choices, and it closes as the focus leaves it.
  const more = panel.getByRole("button", { name: "More for this Concept" });
  const afresh = panel.getByRole("button", { name: "Write afresh" });
  await more.click();
  await expect(afresh).toBeVisible();
  await page.waitForTimeout(250);
  await page.screenshot({ path: test.info().outputPath("menu.png") });
  await page.keyboard.press("ArrowDown");
  await expect(
    panel.getByRole("button", { name: "Start a journey from here…" }),
  ).toBeFocused();
  await page.keyboard.press("End");
  await expect(
    card(page).getByRole("button", { name: "Merge with another Concept…" }),
  ).toBeFocused();
  await page.keyboard.press("Tab");
  await expect(afresh).toBeHidden();

  // A Section's button is reached by the keyboard, and comes forward with it.
  await panel.getByRole("button", { name: "Tell me more" }).click();
  const tray = panel.getByRole("button", {
    name: "Explore this as its own topic",
  });
  await expect(tray).toBeVisible();
  const fill = () => tray.evaluate((e) => getComputedStyle(e).backgroundColor);
  await panel.getByRole("tab", { name: "Read" }).hover();
  expect(await fill()).toBe("rgba(0, 0, 0, 0)");
  await tray.focus();
  await expect.poll(fill).toBe("rgb(230, 233, 226)");

  // A tooltip shows on hover, over the page, and goes with the pointer. Here on something in the text, which scrolls.
  await tray.evaluate((e) => e.setAttribute("data-tip", "Said of a button"));
  await tray.hover();
  const tip = page.getByRole("tooltip");
  await expect(tip).toContainText("Said of a button");
  await page.screenshot({ path: test.info().outputPath("tip.png") });
  await tip.hover();
  await page.waitForTimeout(300);
  await expect(tip).toBeVisible();
  await panel.getByRole("heading", { level: 1 }).hover();
  await expect(tip).toBeHidden();

  // Nor does it stay behind when its control is scrolled away.
  await tray.hover();
  await expect(tip).toBeVisible();
  await panel.locator(".text:visible").evaluate((text) => {
    (text.lastElementChild as HTMLElement).style.paddingBottom = "2000px";
    text.scrollTo(0, 1500);
  });
  await expect(tip).toBeHidden();
  await panel.locator(".text:visible").evaluate((text) => {
    (text.lastElementChild as HTMLElement).style.paddingBottom = "";
    text.scrollTo(0, 0);
  });

  // The keyboard shows a checkbox's, and the pointer may rest on the key it names.
  const age = page.getByRole("checkbox", { name: "Age", exact: true });
  await page.getByRole("checkbox", { name: /^Cross-links/ }).focus();
  await page.keyboard.press("Tab");
  await expect(age).toBeFocused();
  await expect(tip).toContainText("Show how long ago");
  await expect(age).toHaveAccessibleDescription(/Show how long ago/);
  await tip.locator("kbd").hover();
  await page.waitForTimeout(300);
  await expect(tip).toBeVisible();
  await panel.getByRole("heading", { level: 1 }).hover();
  await expect(tip).toBeHidden();

  // Full height is kept for next time.
  const before = await height();
  await panel.getByRole("button", { name: "Full height" }).click();
  await expect.poll(height).toBeGreaterThan(before + 50);
  await page.waitForTimeout(900);
  await page.screenshot({ path: test.info().outputPath("full.png") });
  await page.reload();
  await expectReading(page, root);
  await expect.poll(height).toBeGreaterThan(before + 50);
  await panel.getByRole("button", { name: "Shorter panel" }).click();
  await expect.poll(height).toBe(before);
});
