import { readdir, readFile, rm } from "node:fs/promises";
import { join } from "node:path";
import { expect, test, type Page } from "@playwright/test";
import { openTopicMenu, turnTo } from "./card";
import { webUrl } from "./ports";

// Sharing, from the page's side. With no sign-in there is one Person, who owns everything, so another Person's journey
// is made here by changing the server's answer about one: the server's own tests check who may do what.

const unique = () => `x${Date.now().toString(36)}`;
const menu = (page: Page) => page.getByRole("list", { name: "Journey" });
const card = (page: Page) => page.locator('article.card[aria-hidden="false"]');

async function startJourney(page: Page, concept: string) {
  await page.goto("/");
  await page.getByLabel("What are you curious about?").fill(concept);
  await page.getByRole("button", { name: "Explore", exact: true }).click();
  await expect(card(page).getByRole("status")).toHaveText("Reading");
}

/** Answers for the journey as if Ada owned it and shared it with `access`. */
async function asAdas(page: Page, access: "read" | "edit") {
  await page.route(/\/api\/journeys\/[0-9a-f-]{36}$/, async (route) => {
    if (route.request().method() !== "GET") return route.fallback();
    const response = await route.fetch();
    const view = await response.json();
    await route.fulfill({
      response,
      json: {
        ...view,
        owner: { id: "00000000-0000-0000-0000-0000000000ad", name: "Ada" },
        access,
        sharing: access,
      },
    });
  });
}

test("a shared journey keeps the menu on a phone screen", async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 640 });
  await startJourney(page, `Basalt ${unique()}`);
  await asAdas(page, "edit");
  await page.reload();
  await expect(page.getByText("Ada’s journey, shared to add to")).toBeVisible();
  await page.getByRole("button", { name: "Journey", exact: true }).click();
  await expect(menu(page)).toBeInViewport({ ratio: 1 });
  await page.getByRole("button", { name: "Menu", exact: true }).click();
  await expect(menu(page)).toBeHidden();
  await expect(page.getByRole("list", { name: "Menu" })).toBeInViewport({
    ratio: 1,
  });
});

test("a journey shared to read can be read, and nothing more", async ({
  page,
}) => {
  await startJourney(page, `Basalt ${unique()}`);
  await asAdas(page, "read");
  await page.reload();
  await expect(card(page).getByRole("status")).toHaveText("Reading");

  await expect(page.getByText("Ada’s journey, shared to read")).toBeVisible();
  await expect(
    card(page).getByText("Shared with you to read, so it can’t be added to."),
  ).toBeVisible();
  await openTopicMenu(card(page));
  for (const name of ["Tell me more", "More topics", "Write afresh"])
    await expect(card(page).getByRole("button", { name })).toHaveCount(0);
  await expect(
    card(page).getByRole("button", { name: "Explore this as its own topic" }),
  ).toHaveCount(0);
  await expect(page.getByRole("button", { name: /for later$/ })).toHaveCount(0);

  // A Related Topic not yet explored stays as it is.
  const topic = card(page)
    .getByRole("navigation", { name: "Related topics" })
    .getByRole("button")
    .first();
  if (await topic.count()) {
    const name = await topic.locator("strong").textContent();
    await topic.click();
    await expect(card(page).getByRole("heading", { level: 1 })).not.toHaveText(
      name!,
    );
  }

  await page.getByRole("button", { name: "Journey", exact: true }).click();
  await expect(menu(page).getByText("Export journey")).toBeVisible();
  for (const name of ["Share…", "Delete journey…"])
    await expect(menu(page).getByText(name, { exact: true })).toHaveCount(0);
});

test("someone who may only read is told of their daily cap before they chat", async ({
  page,
}) => {
  await startJourney(page, `Basalt ${unique()}`);
  await asAdas(page, "read");
  const none = {
    cost: 0,
    inputTokens: 0,
    outputTokens: 0,
    calls: 0,
    unpriced: 0,
  };
  await page.route("**/api/me/costs", (route) =>
    route.fulfill({
      json: {
        total: none,
        thisMonth: none,
        today: none,
        dailyCap: {
          amount: 1,
          reached: "personDailyCap",
          resetsAt: new Date(Date.now() + 3_600_000).toISOString(),
        },
      },
    }),
  );
  await page.reload();
  await expect(
    card(page).getByText(/^You've reached your daily cap for AI writing\./),
  ).toBeVisible();
});

test("a journey shared to edit can be added to, but not shared or deleted", async ({
  page,
}) => {
  await startJourney(page, `Gabbro ${unique()}`);
  await asAdas(page, "edit");
  await page.reload();
  await expect(card(page).getByRole("status")).toHaveText("Reading");

  await expect(page.getByText("Ada’s journey, shared to add to")).toBeVisible();
  await expect(
    card(page).getByRole("button", { name: "Tell me more" }),
  ).toBeEnabled();
  await page.getByRole("button", { name: "Journey", exact: true }).click();
  for (const name of ["Share…", "Delete journey…"])
    await expect(menu(page).getByText(name, { exact: true })).toHaveCount(0);
});

test("the owner shares a journey a step at a time, asked each time", async ({
  page,
}) => {
  const concept = `Diorite ${unique()}`;
  await startJourney(page, concept);

  await page.getByRole("button", { name: "Journey", exact: true }).click();
  await menu(page).getByText("Share…").click();
  const share = page.getByRole("dialog", { name: `Share “${concept}”` });
  await expect(share).toContainText("Only you");
  await share.getByRole("button", { name: "Everyone can read it…" }).click();

  const ask = page.getByRole("dialog", {
    name: `Let everyone read “${concept}”?`,
  });
  await expect(ask).toContainText("including those invited later");
  await expect(ask).toContainText("never narrowed or undone");
  // Not now asks nothing of the server.
  await ask.getByRole("button", { name: "Not now" }).click();
  await expect(share).toContainText("Only you");

  await share.getByRole("button", { name: "Everyone can read it…" }).click();
  await ask.getByRole("button", { name: "Share to read" }).click();
  await expect(share).toContainText("Everyone can read it");
  // Narrower is never offered.
  await expect(
    share.getByRole("button", { name: "Everyone can read it…" }),
  ).toHaveCount(0);
  await share.getByRole("button", { name: "Close dialog" }).click();
  await expect(page.getByText("Shared with everyone to read")).toBeVisible();

  // The server kept it: the library says so.
  await page.goto("/journeys");
  await expect(
    page.getByRole("link", { name: new RegExp(`^${concept}`) }),
  ).toContainText("Everyone can read");
});

test("the library lists journeys shared with you apart, with whose each is", async ({
  page,
}) => {
  await page.route(/\/api\/journeys\?.*whose=shared/, (route) =>
    route.fulfill({
      json: {
        total: 1,
        subjects: [{ subject: "EarthAndSpace", count: 1 }],
        journeys: [
          {
            id: "01a27121-0000-7000-8000-000000000001",
            name: "Pumice",
            summary: "A light volcanic rock.",
            subject: "EarthAndSpace",
            updatedAt: new Date().toISOString(),
            explored: 3,
            includes: ["Obsidian"],
            owner: { id: "00000000-0000-0000-0000-0000000000ad", name: "Ada" },
            access: "read",
            sharing: "read",
          },
        ],
      },
    }),
  );
  await page.goto("/journeys");
  await page
    .getByRole("navigation", { name: "Whose journeys" })
    .getByRole("button", { name: "Shared with me" })
    .click();
  await expect(page).toHaveURL(/whose=shared/);
  await expect(
    page.getByRole("heading", { name: "Shared with you" }),
  ).toBeVisible();
  const pumice = page.getByRole("link", { name: /^Pumice/ });
  await expect(pumice).toContainText("Ada’s, to read");
  await expect(page.getByRole("button", { name: "Delete Pumice" })).toHaveCount(
    0,
  );
});

test("a public link shows the journey to anyone, read only, until it is turned off", async ({
  page,
  browser,
}) => {
  const concept = `Scoria ${unique()}`;
  await startJourney(page, concept);

  await page.getByRole("button", { name: "Journey", exact: true }).click();
  await menu(page).getByText("Share…").click();
  const share = page.getByRole("dialog", { name: `Share “${concept}”` });
  await expect(share).toContainText("Off.");
  await share.getByRole("button", { name: "Turn on the public link" }).click();
  const preview = page.getByRole("dialog", {
    name: `Make “${concept}” public?`,
  });
  await expect(preview).toContainText("1 topic");
  await expect(preview).not.toContainText("Worth a look first");
  await preview.getByRole("button", { name: "Not now" }).click();
  await expect(share).toContainText("Off.");
  await share.getByRole("button", { name: "Turn on the public link" }).click();
  await page.getByRole("button", { name: "Make it public" }).click();
  const address = await share.getByLabel("The public link").inputValue();
  expect(address).toMatch(new RegExp(`^${webUrl}/p/[\\w-]{43}$`));

  const refreshed = page.waitForResponse((r) =>
    r.url().endsWith("/public/preview"),
  );
  await share
    .getByRole("button", { name: "What it shows", exact: true })
    .click();
  await refreshed;
  const review = page.getByRole("dialog", {
    name: /What the public link shows/,
  });
  await expect(review).toContainText("They won’t see");
  await expect(
    review.getByRole("button", { name: "Make it public" }),
  ).toHaveCount(0);
  await review.getByRole("button", { name: "Done" }).click();
  await expect(share.getByLabel("The public link")).toHaveValue(address);
  // Someone else, with no cookies of this app's.
  const stranger = await browser.newContext();
  const theirs = await stranger.newPage();
  await theirs.goto(address);
  await expect(card(theirs).getByRole("heading", { level: 1 })).toHaveText(
    concept,
  );
  await expect(card(theirs).locator(".text:visible")).toContainText(
    "is explained here",
  );
  await expect(
    card(theirs).getByText("Shared by its link, to read."),
  ).toBeVisible();
  await expect(
    theirs.getByRole("button", { name: /^(Menu|Journey)$/ }),
  ).toHaveCount(0);
  for (const name of ["Tell me more", "More for this Concept"])
    await expect(card(theirs).getByRole("button", { name })).toHaveCount(0);
  await expect(card(theirs).getByText("Yours")).toHaveCount(0);

  // Turned off, the address stops working for good, and the owner is asked first.
  await share.getByRole("button", { name: "Turn off…" }).click();
  const ask = page.getByRole("dialog", { name: "Turn off the public link?" });
  await expect(ask).toContainText("stops working for good");
  await ask.getByRole("button", { name: "Turn off", exact: true }).click();
  await expect(share).toContainText("Off.");

  await theirs.reload();
  await expect(
    theirs.getByRole("heading", { name: "This journey can’t be shown" }),
  ).toBeVisible();
  await stranger.close();

  // On again, it is a new address.
  await share.getByRole("button", { name: "Turn on the public link" }).click();
  await page.getByRole("button", { name: "Make it public" }).click();
  await expect(share.getByLabel("The public link")).not.toHaveValue(address);
});

test("a journey its owner lists is found, opened and left again by any visitor, until it is off the list", async ({
  page,
  browser,
}) => {
  const concept = `Tephra ${unique()}`;
  await startJourney(page, concept);
  await page.getByRole("button", { name: "Journey", exact: true }).click();
  await menu(page).getByText("Share…").click();
  const share = page.getByRole("dialog", { name: `Share “${concept}”` });
  // Only a journey with a public link can be listed.
  await expect(share).toContainText("Off.");
  await expect(share.getByRole("heading", { name: "Public list" })).toHaveCount(
    0,
  );
  await share.getByRole("button", { name: "Turn on the public link" }).click();
  await page.getByRole("button", { name: "Make it public" }).click();
  const address = await share.getByLabel("The public link").inputValue();
  await expect(share).toContainText("Not on it.");
  await share.getByRole("button", { name: "Put it on the list" }).click();
  await expect(share).toContainText("On it. Anyone who visits");
  await page.screenshot({ path: test.info().outputPath("share-listed.png") });

  const stranger = await browser.newContext({ baseURL: webUrl });
  const theirs = await stranger.newPage();
  const listed = theirs.getByRole("link", { name: new RegExp(concept) });
  await theirs.goto("/p");
  await expect(listed).toContainText(/\d+ topics?/);
  await listed.click();
  await expect(card(theirs).getByRole("heading", { level: 1 })).toHaveText(
    concept,
  );
  // An address of its own, with nothing left in it of where the visitor came from.
  expect(theirs.url()).toMatch(new RegExp(`^${webUrl}/p/[\\w-]{43}$`));
  expect(theirs.url()).not.toBe(address);
  await theirs.setViewportSize({ width: 375, height: 760 });
  await theirs.reload();
  await expect(card(theirs).getByRole("heading", { level: 1 })).toHaveText(
    concept,
  );
  await expect(
    card(theirs).getByText("On the Public list, to read."),
  ).toBeVisible();
  const back = theirs.getByRole("link", { name: "All public journeys" });
  expect((await back.boundingBox())!.height).toBeGreaterThanOrEqual(44);
  await theirs.screenshot({ path: test.info().outputPath("from-list.png") });
  await back.click();
  await expect(theirs).toHaveURL("/p");
  await listed.click();
  await expect(card(theirs).getByRole("heading", { level: 1 })).toHaveText(
    concept,
  );

  // Everyone who may open it is told, on the map, in the library and on both overviews.
  await share.getByRole("button", { name: "Close dialog" }).click();
  await expect(page.locator(".whose-journey")).toHaveText("On the Public list");
  await page.getByRole("button", { name: "Journey", exact: true }).click();
  await menu(page).getByText("Set goal…").click();
  const goal = page.getByRole("dialog", { name: "Set goal" });
  await expect(goal).toContainText("Any visitor to the Public list sees it");
  await goal.getByRole("button", { name: "Cancel" }).click();
  const journey = page.url();
  await page.goto("/journeys");
  await expect(
    page.getByRole("link", { name: new RegExp(`^${concept}`) }),
  ).toContainText("On the Public list");
  await page.goto(`${journey}/overview`);
  await expect(page.getByRole("main")).toContainText(
    "It is on the Public list",
  );
  await page.goto("/overview");
  await expect(
    page
      .getByRole("main")
      .locator("section", {
        has: page.getByRole("heading", { name: "On the Public list" }),
      })
      .getByRole("link", { name: concept }),
  ).toBeVisible();

  // Off the list, only the list's address ends.
  await page.goto(journey);
  await page.getByRole("button", { name: "Journey", exact: true }).click();
  await menu(page).getByText("Share…").click();
  const off = share.getByRole("button", { name: "Take it off the list" });
  await off.focus();
  await page.keyboard.press("Enter");
  await expect(share).toContainText("Not on it.");
  await expect(
    share.getByRole("button", { name: "Put it on the list" }),
  ).toBeFocused();
  await theirs.reload();
  await expect(
    theirs.getByRole("heading", { name: "This journey can’t be shown" }),
  ).toBeVisible();
  await theirs.getByRole("link", { name: "Public journeys" }).click();
  await expect(
    theirs.getByRole("heading", { name: "Public journeys" }),
  ).toBeVisible();
  await expect(listed).toHaveCount(0);
  await theirs.goto(address);
  await expect(card(theirs).getByRole("heading", { level: 1 })).toHaveText(
    concept,
  );
  await stranger.close();

  // Turning the link off says that the listing goes too, and it does.
  await share.getByRole("button", { name: "Put it on the list" }).click();
  await share.getByRole("button", { name: "Turn off…" }).click();
  const ask = page.getByRole("dialog", { name: "Turn off the public link?" });
  await expect(ask).toContainText("off the Public list");
  await ask.getByRole("button", { name: "Turn off", exact: true }).click();
  await share.getByRole("button", { name: "Turn on the public link" }).click();
  await page.getByRole("button", { name: "Make it public" }).click();
  await expect(share).toContainText("Not on it.");

  // So does archiving, which says so in the menu.
  await share.getByRole("button", { name: "Put it on the list" }).click();
  await share.getByRole("button", { name: "Close dialog" }).click();
  await page.getByRole("button", { name: "Journey", exact: true }).click();
  await expect(menu(page)).toContainText("Takes it off the Public list too");
  await menu(page).getByRole("button", { name: "Archive journey" }).click();
  await expect(page.locator(".whose-journey")).toHaveCount(0);
  await page.getByRole("button", { name: "Journey", exact: true }).click();
  await menu(page).getByText("Share…").click();
  await expect(
    share.getByRole("button", { name: "Put it on the list" }),
  ).toBeDisabled();
});

test("journey Assets on a phone survive unlinking, respect visibility and confirm deletion", async ({
  page,
  browser,
}) => {
  await page.setViewportSize({ width: 375, height: 760 });
  const name = `Basalt ${unique()}`;
  await startJourney(page, name);
  const image = await card(page).screenshot();
  const show = page.getByRole("tab", { name: /^Assets/ });
  await show.click();
  const dialog = page.locator(".journey-assets");
  const button = (label: string) =>
    dialog.getByRole("button", { name: label, exact: true });
  await expect(dialog).toContainText("No Assets here yet.");
  await dialog.screenshot({ path: test.info().outputPath("none.png") });
  // One press opens the picker. Closing it with nothing chosen changes nothing.
  const opened = page.waitForEvent("filechooser");
  await button("Add an image or PDF").click();
  const chooser = await opened;
  const file = dialog.locator('input[type="file"]');
  await file.dispatchEvent("cancel", { bubbles: true });
  await expect(dialog).toContainText("No Assets here yet.");
  await chooser.setFiles({
    name: "notes.txt",
    mimeType: "text/plain",
    buffer: Buffer.from("notes"),
  });
  await expect(dialog.getByRole("alert")).toContainText("Choose a PDF or a");
  await file.setInputFiles({
    name: "bad.png",
    mimeType: "image/png",
    buffer: Buffer.from("bad"),
  });
  await expect(dialog.getByLabel("Title")).toHaveValue("bad");
  await expect(dialog).toContainText("It starts personal");
  await button("Save").click();
  await expect(dialog.getByRole("alert")).toContainText("read");
  await file.setInputFiles({
    name: "lava.png",
    mimeType: "image/png",
    buffer: image,
  });
  await expect(dialog.getByRole("alert")).toHaveCount(0);
  await expect(dialog.getByLabel("Title")).toHaveValue("lava");
  await dialog.getByLabel("Title").fill("Lava layers");
  await dialog.screenshot({ path: test.info().outputPath("adding.png") });
  // Looking at the text again loses nothing chosen here.
  await page.getByRole("tab", { name: "Read" }).click();
  await expect(dialog).toBeHidden();
  await show.click();
  await expect(dialog.getByLabel("Title")).toHaveValue("Lava layers");
  let save = () => {};
  const saving = new Promise<void>((resolve) => (save = resolve));
  await page.route("**/api/journeys/*/assets", async (route) => {
    if (route.request().method() === "POST") await saving;
    await route.continue();
  });
  await button("Save").click();
  await expect(dialog.getByRole("status")).toHaveText("Saving…");
  save();
  await expect(dialog).toContainText("Saved as an Asset.");
  await expect(
    dialog.getByRole("heading", { name: "Lava layers" }),
  ).toBeFocused();
  await expect(dialog.getByText("Personal", { exact: false })).toBeVisible();
  const select = dialog.getByLabel("Link to another Concept");
  const other = await select.locator("option").nth(1).innerText();
  await select.selectOption({ label: other });
  await button("Link").click();
  await expect(button(`Unlink ${other}`)).toBeVisible();
  await dialog.screenshot({ path: test.info().outputPath("linked.png") });
  await button(`Unlink ${name}`).click();
  await expect(button(`Unlink ${name}`)).toHaveCount(0);
  await button(`Unlink ${other}`).click();
  await expect(dialog).toContainText("No links yet");
  await button("All Assets").click();
  await expect(dialog).toContainText(
    "Nothing is linked here yet. This journey keeps 1.",
  );
  await button("Show the whole journey").click();
  await dialog.screenshot({ path: test.info().outputPath("gallery.png") });
  const tile = dialog.getByRole("button", { name: /^Lava layers/ });
  await expect(tile).toContainText("Image · Personal");
  await tile.click();
  await select.selectOption({ label: name });
  await button("Link").click();
  await expect(button(`Unlink ${name}`)).toBeVisible();
  // Escape steps back from the Asset to the list, and then to the text.
  await expect(show).toHaveText("Assets1");
  await page.keyboard.press("Escape");
  await expect(tile).toBeFocused();
  await page.keyboard.press("Escape");
  await expect(dialog).toBeHidden();
  await expect(page.getByRole("tab", { name: "Read" })).toHaveAttribute(
    "aria-selected",
    "true",
  );
  await page.getByRole("button", { name: "Journey", exact: true }).click();
  await menu(page).getByText("Share…").click();
  const share = page.getByRole("dialog", { name: `Share “${name}”` });
  await share.getByRole("button", { name: "Turn on the public link" }).click();
  await page.getByText("1 personal Asset", { exact: true }).click();
  await page
    .getByRole("dialog")
    .getByRole("button", { name: "Lava layers" })
    .click();
  await expect(
    dialog.getByRole("heading", { name: "Lava layers" }),
  ).toBeFocused();
  await expect(dialog).not.toContainText("Saved as an Asset.");
  await page.keyboard.press("Escape");
  await page.keyboard.press("Escape");
  await page.getByRole("button", { name: "Journey", exact: true }).click();
  await menu(page).getByText("Share…").click();
  await share.getByRole("button", { name: "Turn on the public link" }).click();
  await page.getByRole("button", { name: "Make it public" }).click();
  const address = await share.getByLabel("The public link").inputValue();
  await page.keyboard.press("Escape");
  const visitor = await browser.newPage();
  await visitor.goto(address);
  // Nothing there is public, so there is no tab for it.
  const openPublic = visitor.getByRole("tab", { name: /^Assets/ });
  await expect(visitor.getByRole("tab", { name: "Read" })).toBeVisible();
  await expect(openPublic).toHaveCount(0);
  // The journey's menu shows them all, whichever Concept has them.
  await page.getByRole("button", { name: "Journey", exact: true }).click();
  await menu(page).getByText("Assets (1)").click();
  await expect(button("Whole journey (1)")).toHaveAttribute(
    "aria-pressed",
    "true",
  );
  await tile.click();
  await button("Make public").click();
  await expect(button("Make personal")).toBeVisible();
  await visitor.reload();
  await openPublic.click();
  await visitor.getByRole("button", { name: /^Lava layers/ }).click();
  await expect
    .poll(() =>
      visitor
        .getByRole("img", { name: "Lava layers" })
        .evaluate((img) => (img as HTMLImageElement).naturalWidth),
    )
    .toBeGreaterThan(0);
  await expect(visitor.getByRole("button", { name: "Delete…" })).toHaveCount(0);
  await visitor.close();
  await button("Make personal").click();
  await expect(button("Make public")).toBeVisible();
  await button("Delete…").click();
  await expect(dialog.getByRole("alert")).toContainText(name);
  await expect(button("Keep it")).toBeFocused();
  await dialog.screenshot({ path: test.info().outputPath("deleting.png") });
  await button("Keep it").click();
  await expect(button("Delete…")).toBeFocused();
  await button("Delete…").click();
  await button("Delete Image").click();
  await expect(dialog).toContainText("No Assets here yet.");
});

/** Imports a journey with something of each kind that the public preview lists. Answers its id and name. */
async function importEverything(page: Page) {
  const name = `Trust ${unique()}`;
  await startJourney(page, name);
  const file = await (
    await page.request.get(`/api${new URL(page.url()).pathname}/export`)
  ).json();
  const start = file.concepts.find((c: any) => c.parentId === null);
  const at = start.exploredAt;
  const paper = await page.context().newPage();
  const pdf = async (title: string) => {
    await paper.setContent(`<h1>${title} ${unique()}</h1>`);
    return paper.pdf();
  };
  const [notes, lost, cited] = [
    await pdf("Notes"),
    await pdf("Lost"),
    await pdf("Cited"),
  ];
  await paper.close();
  const hex = () => crypto.randomUUID().replaceAll("-", "");
  const [citedId, looseId, bridgeId] = [hex(), `t${hex()}`, `b${hex()}`];
  const passage = (source: string, title: string, text: string, more = {}) => ({
    source,
    title,
    text,
    heading: null,
    retrievedAt: at,
    visibility: "public",
    ...more,
  });
  const section = (position: number, passages: object[], more = {}) => ({
    ...start.sections[0],
    id: undefined,
    position,
    text: `It fell.${passages.map((_, i) => `[${i + 1}]`).join("")}`,
    topicId: null,
    asset: null,
    media: null,
    sources: null,
    highlights: [],
    visibility: "public",
    passages: passages.map((p, i) => ({ number: i + 1, ...p })),
    ...more,
  });
  const asset = (
    title: string,
    kind: string,
    mediaType: string,
    more = {},
  ) => ({
    id: `a${hex()}`,
    kind,
    origin: "Upload",
    title,
    mediaType,
    width: 0,
    height: 0,
    addedAt: at,
    conceptIds: [start.id],
    data: null,
    visibility: "public",
    ...more,
  });
  const zotero = { itemKey: "SMITH024", byline: "Smith et al., 2024" };
  file.concepts = [
    {
      ...start,
      sections: [
        section(0, [
          ...Array.from({ length: 10 }, (_, i) =>
            passage("wikipedia", "Newspaper", `Newspapers said this, ${i}.`),
          ),
          passage("pages", "On trust", "It did.", {
            itemKey: "https://example.org/trust",
            byline: "example.org",
          }),
          passage("zotero", "A survey", "Trust fell.", zotero),
          passage("zotero", "A survey", "Readers said so.", zotero),
          passage("zotero", "No one’s paper", "It fell.", {
            itemKey: "NOBODY20",
            byline: "Proceedings of the 2024 Trust Conference",
          }),
        ]),
        section(
          1,
          [
            passage("documents", "Cited study", "We asked 400.", {
              itemKey: citedId,
              visibility: "personal",
            }),
          ],
          {
            visibility: "personal",
            sources: [{ sourceId: "documents", use: "Cited" }],
          },
        ),
        section(2, [], {
          agent: { name: "Claude Code", readerId: null, reader: null },
        }),
      ],
      events: [
        { name: "In print", date: "1998", writtenAt: at, visibility: "public" },
        {
          name: "A private date",
          date: "1999",
          writtenAt: at,
          visibility: "personal",
        },
      ],
    },
    {
      ...start,
      id: "made-printing",
      name: "Printing",
      parentId: start.id,
      origin: "Loose",
      sections: [section(0, [])],
      events: [],
      anchor: { sourceId: "plex", itemKey: "item/12" },
      bridgeId,
      hopLabel: "began with",
      looseTopicId: looseId,
      hopEvidence: {
        sourceId: "zotero",
        title: "A survey",
        quote: "Readers said so.",
        personal: true,
      },
    },
  ];
  file.crossLinks = [];
  file.visits = [];
  file.looseTopics = [
    { id: looseId, name: "Printing", why: null, reader: null, createdAt: at },
  ];
  file.bridges = [
    {
      id: bridgeId,
      fromId: start.id,
      reach: "Close",
      reader: null,
      createdAt: at,
    },
  ];
  file.assets = [
    asset("Where we met", "Map", "application/vnd.lapillos.map+json", {
      map: { place: "12 Example Street, Springfield" },
    }),
    asset("Notes", "Document", "application/pdf", {
      data: notes.toString("base64"),
    }),
    asset("Lost paper", "Document", "application/pdf", {
      data: lost.toString("base64"),
    }),
    asset("Cited study", "Document", "application/pdf", {
      id: `a${citedId}`,
      data: cited.toString("base64"),
      conceptIds: [],
      visibility: "personal",
    }),
  ];
  const imported = await page.request.post("/api/journeys/import", {
    data: file,
  });
  expect(imported.ok(), await imported.text()).toBe(true);
  // One file goes from the server, as after putting back a database without its files.
  const folder = process.env.LAPILLOS_E2E_DB!.replace(/\.db$/, "-assets");
  for (const entry of await readdir(folder, {
    recursive: true,
    withFileTypes: true,
  })) {
    const path = join(entry.parentPath, entry.name);
    if (entry.isFile() && (await readFile(path)).equals(lost)) await rm(path);
  }
  return { id: (await imported.json()).id as string, name };
}

test("the public preview says what a visitor gets and what stays out, once it can be read", async ({
  page,
}) => {
  const { id, name } = await importEverything(page);
  await page.goto(`/journeys/${id}`);
  await page.getByRole("button", { name: "Journey", exact: true }).click();
  await menu(page).getByText("Share…").click();
  const share = page.getByRole("dialog", { name: `Share “${name}”` });
  const turnOn = share.getByRole("button", { name: "Turn on the public link" });

  // While it is read the button says so, and keeps the focus when that fails. The link stays off.
  const route = "**/public/preview";
  let fail = () => {};
  const failing = new Promise<void>((resolve) => (fail = resolve));
  await page.route(route, async (r) => {
    await failing;
    await r.fulfill({ status: 500, body: "" });
  });
  await turnOn.click();
  const reading = share.getByRole("button", { name: "Reading what it shows…" });
  await expect(reading).toHaveAttribute("aria-disabled", "true");
  await expect(reading).toBeFocused();
  fail();
  await expect(share.getByRole("alert")).toBeVisible();
  await expect(turnOn).toBeFocused();
  await expect(share).toContainText("Off.");
  await page.unroute(route);

  await turnOn.click();
  const preview = page.getByRole("dialog", { name: `Make “${name}” public?` });
  await expect(preview).toContainText("2 topics, 1 event");
  expect(await preview.locator("summary").allTextContents()).toEqual([
    "11 quotes, and 3 more without their words, from 4 works, including 2 from your Zotero library",
    "1 place, with exactly where it is",
    "1 PDF, available to download in full",
    "The title of 1 Asset whose file is missing from the server",
    "1 part by agents who may have used material left out here",
    "1 Zotero paper missing an author or year",
    "1 work quoted 10 or more times",
    "1 part marked personal",
    "1 PDF cited in the text but not linked with a topic",
    "1 event",
    "Which personal item started 1 topic",
    "The words of 3 quotes from your own Sources",
  ]);
  const list = (label: string | RegExp) =>
    preview
      .locator("details")
      .filter({ has: page.locator("summary", { hasText: label }) })
      .getByRole("listitem");
  for (const summary of await preview.locator("summary").all())
    await summary.click();
  await expect(list(/^11 quotes/)).toHaveText([
    "NewspaperWikipedia, 10 quotes, 1 topic, 240 characters",
    "A survey — Smith et al., 2024your Zotero library, 2 quotes without their words, 1 topic",
    "On trust — example.orgpages you gave, 1 quote, 1 topic, 7 characters",
    "No one’s paper — Proceedings of the 2024 Trust Conferenceyour Zotero library, 1 quote without its words, 1 topic",
  ]);
  // The address goes public with the place, so it is said here.
  await expect(list(/^1 place/)).toHaveText(
    "Where we met (Place)12 Example Street, Springfield",
  );
  await expect(list(/^1 PDF, available/)).toHaveText("Notes");
  await expect(list(/whose file is missing/)).toHaveText("Lost paper (PDF)");
  await expect(list(/not linked with a topic/)).toHaveText("Cited study");
  await expect(list("1 event")).toContainText("A private date (1999)");
  await expect(preview).toContainText(
    "What 1 step of a Bridge was checked against.",
  );
  // What may leak is under what they will see.
  const text = await preview.innerText();
  expect(text.indexOf("which may say what they said")).toBeGreaterThan(-1);
  expect(text.indexOf("which may say what they said")).toBeLessThan(
    text.indexOf("They won’t see"),
  );
  await preview.screenshot({ path: test.info().outputPath("preview.png") });

  // On the Public list, it says that no link is needed.
  await preview.getByRole("button", { name: "Make it public" }).click();
  await share.getByRole("button", { name: "Put it on the list" }).click();
  await expect(share).toContainText("On it.");
  await page.route(route, async (r) => {
    const response = await r.fetch();
    const json = await response.json();
    json.hidden.startedFrom = [{ id: "c999999", name: "Added since" }];
    await r.fulfill({ response, json });
  });
  await share
    .getByRole("button", { name: "See what visitors can read" })
    .click();
  const review = page.getByRole("dialog", {
    name: /What the public link shows/,
  });
  await expect(review).toContainText(
    "It is on the Public list, so anyone who visits can read it",
  );

  // The preview can be newer than the page. A topic the page doesn't have isn't opened, and the page stays.
  await review.getByText("Which personal item started 1 topic").click();
  await review.getByRole("button", { name: "Added since" }).click();
  await expect(review.getByRole("alert")).toContainText(
    "isn’t on this page’s map",
  );
  await review.getByRole("button", { name: "Done" }).click();
  await expect(share).toContainText("On it.");
});

test("a place is read before it is kept, opens in Google Maps, and shows on the public link once public", async ({
  page,
  browser,
}) => {
  await page.setViewportSize({ width: 375, height: 760 });
  // Nothing here may ask Google anything.
  const asked: string[] = [];
  page.on("request", (r) => {
    if (/google|goo\.gl/.test(new URL(r.url()).host)) asked.push(r.url());
  });
  const name = `Etna ${unique()}`;
  await startJourney(page, name);
  await page.getByRole("tab", { name: /^Assets/ }).click();
  const panel = page.locator(".journey-assets");
  const button = (label: string) =>
    panel.getByRole("button", { name: label, exact: true });
  const what = panel.getByLabel("Place, coordinates or Google Maps link");
  await button("Add a place").click();
  await expect(what).toBeFocused();
  await panel.screenshot({ path: test.info().outputPath("asking.png") });

  // As a phone shares one: a name, then a link that doesn't say where it leads.
  await what.fill("Mount Etna https://maps.app.goo.gl/AbCdEf123");
  await button("Continue").click();
  await expect(panel.getByRole("alert")).toContainText("shortened link");

  await what.fill(
    "https://www.google.com/maps/place/Mount+Etna/@37.75,14.99,12z/data=!4m6!3m5!1s0x0:0x0!8m2!3d37.7510042!4d14.9934349!16s!19sChIJaTe5DMzzFhMRR0XvLkQ0AAA",
  );
  await what.press("Enter");
  const place = panel.getByLabel("Place", { exact: true });
  const title = panel.getByLabel("Title");
  await expect(place).toHaveValue("Mount Etna");
  await expect(
    panel.getByRole("heading", { name: `Add a place to ${name}` }),
  ).toBeFocused();
  await expect(panel.getByLabel("Latitude")).toHaveValue("37.7510042");
  await expect(panel.getByLabel("Longitude")).toHaveValue("14.9934349");
  await expect(panel.getByLabel("Zoom")).toHaveValue("12");
  const check = panel.getByRole("link", { name: "Try it in Google Maps" });
  await expect(check).toHaveAttribute(
    "href",
    /query=Mount%20Etna&query_place_id=ChIJaTe5DMzzFhMRR0XvLkQ0AAA$/,
  );
  await panel.screenshot({ path: test.info().outputPath("read.png") });

  // Changed, its link has to be made again, and the id of the place it was goes.
  await place.fill("Mount Etna, Sicily");
  await expect(check).toHaveCount(0);
  await button("Check the changes").click();
  await expect(check).toHaveAttribute(
    "href",
    /query=Mount%20Etna%2C%20Sicily$/,
  );
  await expect(check).toBeFocused();
  await expect(title).toHaveValue("Mount Etna, Sicily");
  await panel.getByLabel("Zoom").fill("near");
  await button("Save").click();
  await expect(panel.getByRole("alert")).toContainText("The zoom is a number");
  await panel.getByLabel("Zoom").fill("40");
  await button("Save").click();
  await expect(panel.getByRole("alert")).toContainText("from 0 to 21");
  await panel.getByLabel("Zoom").fill("12");
  // The reader's own title stays, whatever is checked after it.
  await title.fill("The volcano");
  await button("Check the changes").click();
  await expect(check).toBeVisible();
  await expect(panel.getByRole("alert")).toHaveCount(0);
  await panel.getByLabel("Zoom").fill("11");
  await button("Save").click();
  await expect(panel).toContainText("Saved as an Asset.");
  await expect(
    panel.getByRole("heading", { name: "The volcano" }),
  ).toBeFocused();
  await expect(panel).toContainText("Mount Etna, Sicily");
  await expect(panel).toContainText("shows exactly where it is");
  const open = panel.getByRole("link", { name: "Open in Google Maps" });
  await expect(open).toHaveAttribute("target", "_blank");
  await expect(open).toHaveAttribute("rel", "noreferrer");
  await panel.screenshot({ path: test.info().outputPath("place.png") });
  await button("Make public").click();
  await expect(button("Make personal")).toBeVisible();
  await expect(panel).not.toContainText("shows exactly where it is");
  await button("All Assets").click();
  const tile = panel.getByRole("button", { name: /^The volcano/ });
  await expect(tile).toBeFocused();
  await expect(tile).toContainText("Place");
  await panel.screenshot({ path: test.info().outputPath("tile.png") });

  // Coordinates alone, and Cancel keeps nothing.
  await button("Add a place").click();
  await what.fill("37.75, 14.99");
  await button("Continue").click();
  await expect(place).toHaveValue("");
  await expect(title).toHaveValue("37.75, 14.99");
  await button("Cancel").click();
  // An id with no name is of the place at its coordinates, so it goes with them.
  await button("Add a place").click();
  await what.fill(
    "https://www.google.com/maps/search/?api=1&query=37.75,14.99&query_place_id=ChIJaTe5DMzzFhMRR0XvLkQ0AAA",
  );
  await button("Continue").click();
  await expect(check).toHaveAttribute("href", /query_place_id=/);
  await panel.getByLabel("Latitude").fill("38.1");
  await button("Check the changes").click();
  await expect(check).toHaveAttribute("href", /query=38\.1%2C14\.99$/);
  await button("Cancel").click();
  await expect(button("This Concept (1)")).toBeVisible();

  await page.getByRole("button", { name: "Journey", exact: true }).click();
  await menu(page).getByText("Share…").click();
  const share = page.getByRole("dialog", { name: `Share “${name}”` });
  await share.getByRole("button", { name: "Turn on the public link" }).click();
  await page.getByRole("button", { name: "Make it public" }).click();
  const address = await share.getByLabel("The public link").inputValue();
  const visitor = await browser.newPage();
  visitor.on("request", (r) => {
    if (/google|goo\.gl/.test(new URL(r.url()).host)) asked.push(r.url());
  });
  await visitor.goto(address);
  await visitor.getByRole("tab", { name: /^Assets/ }).click();
  await visitor.getByRole("button", { name: /^The volcano/ }).click();
  await expect(
    visitor.getByRole("link", { name: "Open in Google Maps" }),
  ).toHaveAttribute("href", /query=Mount%20Etna%2C%20Sicily$/);
  await expect(visitor.getByRole("img", { name: "The volcano" })).toHaveCount(
    0,
  );
  await visitor.close();
  expect(asked).toEqual([]);
});

test("a place named in the text is saved from the words selected", async ({
  page,
}) => {
  const name = `Etna ${unique()}`;
  await startJourney(page, name);
  const select = (words: string) =>
    card(page)
      .locator(".text:visible > section")
      .first()
      .evaluate((section, words) => {
        const walker = document.createTreeWalker(section, NodeFilter.SHOW_TEXT);
        for (let node = walker.nextNode(); node; node = walker.nextNode()) {
          const at = node.textContent!.indexOf(words);
          if (at < 0) continue;
          const range = document.createRange();
          range.setStart(node, at);
          range.setEnd(node, at + words.length);
          getSelection()!.removeAllRanges();
          getSelection()!.addRange(range);
          return;
        }
        throw new Error(`“${words}” isn’t in the text`);
      }, words);
  const save = card(page).getByRole("button", {
    name: "Save “fixed list” as a place",
  });
  const what = page.getByLabel("Place, coordinates or Google Maps link");
  const read = page.getByRole("tab", { name: "Read" });

  await select("fixed list");
  await expect(save).toBeVisible();
  await page.screenshot({ path: test.info().outputPath("save-place.png") });
  await save.click();
  await expect(what).toHaveValue("fixed list");
  await expect(what).toBeFocused();
  // Cancelled, it is back to the text, and Assets holds nothing over.
  await page.getByRole("button", { name: "Cancel", exact: true }).click();
  await expect(read).toHaveAttribute("aria-selected", "true");
  await expect(card(page).locator(".text:visible")).toBeFocused();
  await page.getByRole("tab", { name: /^Assets/ }).click();
  await expect(page.locator(".journey-assets")).toContainText(
    "No Assets here yet.",
  );
  await read.click();
  // Escape does the same, once out of the field.
  await select("fixed list");
  await save.click();
  await what.press("Enter");
  await expect(
    page.getByRole("heading", { name: `Add a place to ${name}` }),
  ).toBeFocused();
  await page.keyboard.press("Escape");
  await expect(read).toHaveAttribute("aria-selected", "true");
  await expect(card(page).locator(".text:visible")).toBeFocused();

  await select("fixed list");
  await save.click();
  await what.fill("fixed list, Sicily");
  await what.press("Enter");
  await expect(page.getByLabel("Title")).toHaveValue("fixed list, Sicily");
  await page.getByRole("button", { name: "Save", exact: true }).click();
  await expect(page.locator(".journey-assets")).toContainText(
    "Saved as an Asset.",
  );
  await expect(page.getByRole("tab", { name: /^Assets/ })).toHaveText(
    "Assets1",
  );
  // The words made no topic, so nothing is marked.
  await read.click();
  await expect(card(page).locator(".text mark")).toHaveCount(0);
});

for (const format of ["webp", "png"]) {
  test(`Asset upload preserves transparency and limits dimensions with ${format}`, async ({
    page,
  }) => {
    await startJourney(page, `Ash ${unique()}`);
    const png = await page.evaluate((fallback) => {
      if (fallback) {
        const encode = Object.getOwnPropertyDescriptor(
          HTMLCanvasElement.prototype,
          "toBlob",
        )!.value as HTMLCanvasElement["toBlob"];
        HTMLCanvasElement.prototype.toBlob = function (
          callback,
          type,
          quality,
        ) {
          encode.call(
            this,
            callback,
            type === "image/webp" ? "image/unsupported" : type,
            quality,
          );
        };
      }
      const canvas = document.createElement("canvas");
      canvas.width = 2048;
      canvas.height = 128;
      canvas.getContext("2d")!.fillRect(1024, 0, 1024, 128);
      return canvas.toDataURL().split(",")[1];
    }, format === "png");
    await turnTo(card(page), "Assets");
    const dialog = page.locator(".journey-assets");
    await dialog.locator('input[type="file"]').setInputFiles({
      name: "Ash.png",
      mimeType: "image/png",
      buffer: Buffer.from(png, "base64"),
    });
    const saved = page.waitForResponse(
      (r) => r.request().method() === "POST" && r.url().endsWith("/assets"),
    );
    await dialog.getByRole("button", { name: "Save", exact: true }).click();
    expect(await (await saved).json()).toMatchObject({
      title: "Ash",
      mediaType: `image/${format}`,
      width: 1536,
      height: 96,
    });
    const alpha = await dialog
      .locator("img.asset-preview")
      .evaluate(async (el: HTMLImageElement) => {
        await el.decode();
        const ctx = document.createElement("canvas").getContext("2d")!;
        ctx.drawImage(el, 0, 0, 100, 10);
        return [
          ctx.getImageData(10, 5, 1, 1).data[3],
          ctx.getImageData(90, 5, 1, 1).data[3],
        ];
      });
    expect(alpha).toEqual([0, 255]);
  });
}

test("a PDF keeps its bytes and opens separately from the Concept", async ({
  page,
  browser,
}) => {
  await page.setViewportSize({ width: 375, height: 760 });
  const name = `Research ${unique()}`;
  await startJourney(page, name);
  await turnTo(card(page), "Assets");
  const dialog = page.locator(".journey-assets");
  const file = dialog.locator('input[type="file"]');
  const save = dialog.getByRole("button", { name: "Save", exact: true });
  const pdf = { name: "Study.pdf", mimeType: "application/pdf" };
  await file.setInputFiles({
    ...pdf,
    buffer: Buffer.alloc(5 * 1024 * 1024 + 1),
  });
  // Said before anything is sent.
  await expect(dialog.getByRole("alert")).toContainText("5 MB");
  await expect(save).toHaveCount(0);
  await file.setInputFiles({ ...pdf, buffer: Buffer.from("%PDF-1.7") });
  await save.click();
  await expect(dialog.getByRole("alert")).toContainText("damaged");
  const paper = await page.context().newPage();
  await paper.setContent("<h1>Volcanic rock</h1>");
  const buffer = await paper.pdf();
  await paper.close();
  await file.setInputFiles({ ...pdf, buffer });
  await save.click();
  const link = dialog.getByRole("link", { name: "Open the PDF" });
  await expect(link).toHaveAttribute("target", "_blank");
  await expect(dialog).toContainText("including metadata");
  await expect(dialog.getByRole("button", { name: "Delete…" })).toBeVisible();
  await dialog.getByRole("button", { name: "All Assets" }).click();
  await dialog.getByRole("button", { name: /^Study PDF/ }).click();
  await expect(link).toBeVisible();
  const select = dialog.getByLabel("Link to another Concept");
  const other = await select.locator("option").nth(1).innerText();
  await select.selectOption({ label: other });
  await dialog.getByRole("button", { name: "Link", exact: true }).click();
  await expect(
    dialog.getByRole("button", { name: `Unlink ${other}` }),
  ).toBeVisible();

  const api = page.request;
  const base = `/api${new URL(page.url()).pathname}`;
  const { link: address } = await (await api.put(`${base}/public`)).json();
  const visitor = await browser.newPage();
  await visitor.goto(address);
  const show = visitor.getByRole("tab", { name: /^Assets/ });
  await expect(visitor.getByRole("tab", { name: "Read" })).toBeVisible();
  await expect(show).toHaveCount(0);
  const redacted = await (
    await api.get(`${base}/export?personalText=false`)
  ).json();
  expect(redacted.assets).toEqual([]);
  const exported = await (await api.get(`${base}/export`)).json();
  expect(exported.assets).toHaveLength(1);
  expect(exported.assets[0].data).toBe(buffer.toString("base64"));

  await dialog.getByRole("button", { name: "Make public" }).click();
  await expect(
    dialog.getByRole("button", { name: "Make personal" }),
  ).toBeVisible();
  await visitor.reload();
  await show.click();
  await visitor.getByRole("button", { name: /^Study PDF/ }).click();
  const publicUrl = await visitor
    .getByRole("link", { name: "Open the PDF" })
    .getAttribute("href");
  const response = await visitor.request.get(publicUrl!);
  expect(response.headers()["content-type"]).toContain("application/pdf");
  expect((await response.body()).equals(buffer)).toBe(true);
  await dialog.getByRole("button", { name: "Make personal" }).click();
  await expect(
    dialog.getByRole("button", { name: "Make public" }),
  ).toBeVisible();
  expect((await visitor.request.get(publicUrl!)).status()).toBe(404);
  await visitor.close();

  await dialog.getByRole("button", { name: "Delete…" }).click();
  await expect(dialog.getByRole("alert")).toContainText(other);
  await dialog.getByRole("button", { name: "Delete PDF" }).click();
  await expect(dialog).toContainText("No Assets here yet.");

  // A portable export must restore both links and the file after the original is gone.
  const imported = await api.post("/api/journeys/import", { data: exported });
  expect(imported.ok()).toBe(true);
  const { id } = await imported.json();
  const restored = await (await api.get(`/api/journeys/${id}/assets`)).json();
  expect(restored).toHaveLength(1);
  expect(restored[0]).toMatchObject({
    kind: "Document",
    visibility: "personal",
    title: "Study",
  });
  expect(
    restored[0].concepts.map((c: { name: string }) => c.name).toSorted(),
  ).toEqual([name, other].toSorted());
  expect((await (await api.get(restored[0].url)).body()).equals(buffer)).toBe(
    true,
  );
});

test("an Asset whose file is missing says so, as do an export and an import without it", async ({
  page,
}) => {
  const name = `Tuff ${unique()}`;
  await startJourney(page, name);
  await turnTo(card(page), "Assets");
  const dialog = page.locator(".journey-assets");
  const paper = await page.context().newPage();
  await paper.setContent(`<h1>Field notes ${unique()}</h1>`);
  const buffer = await paper.pdf();
  await paper.close();
  await dialog.locator('input[type="file"]').setInputFiles({
    name: "Field notes.pdf",
    mimeType: "application/pdf",
    buffer,
  });
  await dialog.getByRole("button", { name: "Save", exact: true }).click();
  await expect(
    dialog.getByRole("link", { name: "Open the PDF" }),
  ).toBeVisible();

  // An export too large to import again is said to be, before the download.
  const measured = "**/api/journeys/*/export/tooLarge";
  await page.route(measured, async (route) => {
    const response = await route.fetch();
    expect(await response.json()).toEqual({
      journey: false,
      repository: false,
    });
    await route.fulfill({ json: { journey: true, repository: false } });
  });
  await page.reload();
  await page.getByRole("button", { name: "Journey", exact: true }).click();
  await expect(
    page.getByRole("list", { name: "Journey" }).getByText(/^Over 20 MB/),
  ).toHaveCount(1);
  await page.unroute(measured);

  // The file goes from the server, as after putting back a database without its files.
  const folder = process.env.LAPILLOS_E2E_DB!.replace(/\.db$/, "-assets");
  for (const entry of await readdir(folder, {
    recursive: true,
    withFileTypes: true,
  })) {
    const path = join(entry.parentPath, entry.name);
    if (entry.isFile() && (await readFile(path)).equals(buffer)) await rm(path);
  }

  await page.reload();
  await turnTo(card(page), "Assets");
  await dialog
    .getByRole("button", { name: /^Field notes PDF · File missing/ })
    .click();
  await expect(dialog.getByRole("status")).toHaveText(
    "This PDF’s file is missing from the server.",
  );
  await expect(dialog.getByRole("link", { name: "Open the PDF" })).toHaveCount(
    0,
  );
  await expect(dialog.getByRole("button", { name: "Delete…" })).toBeVisible();
  // Changing it doesn't bring the file back.
  await dialog.getByRole("button", { name: /^Unlink / }).click();
  await expect(dialog.getByText("No links yet.")).toBeVisible();
  await expect(dialog.getByRole("status")).toHaveText(
    "This PDF’s file is missing from the server.",
  );
  await turnTo(card(page), "Read");

  // An export says so before the download. It is personal, so an export for a repository has nothing to leave out.
  await page.getByRole("button", { name: "Journey", exact: true }).click();
  const menu = page.getByRole("list", { name: "Journey" });
  await expect(menu.getByText(/^Without /)).toHaveText(
    "Without 1 file: Field notes, missing from the server",
  );
  const downloading = page.waitForEvent("download");
  await menu.getByRole("link", { name: "Export journey" }).click();
  const exported = await (await downloading).path();

  await page.goto("/journeys");
  await page.getByLabel("Import journey").setInputFiles(exported);
  const said = page.getByRole("status").filter({ hasText: "Imported" });
  await expect(said).toContainText("without 1 file: Field notes, already");
  // The shelves show it beside the one it was exported from.
  await expect(
    page.getByRole("link", { name: new RegExp(`^${name}`) }),
  ).toHaveCount(2);
  await said.getByRole("button", { name: "Open the journey" }).click();
  await expect(card(page).getByRole("status")).toHaveText("Reading");
});

test("a question is answered from a PDF kept with the journey, cited by its page and personal at first", async ({
  page,
  browser,
}) => {
  await startJourney(page, `Lahar ${unique()}`);
  const base = `/api${new URL(page.url()).pathname}`;
  const paper = await page.context().newPage();
  const keep = async (name: string, html: string) => {
    await paper.setContent(html);
    const kept = await page.request.post(`${base}/assets`, {
      multipart: {
        file: {
          name: `${name}.pdf`,
          mimeType: "application/pdf",
          buffer: await paper.pdf(),
        },
      },
    });
    expect(kept.status()).toBe(201);
  };
  await keep(
    "Field notes",
    `<h1>Lahars</h1>${"<p>The lahar in the valley took nine hours to cool, as the river ran over it all night.</p>".repeat(12)}`,
  );
  await keep(
    "Scan",
    '<svg width="300" height="300"><circle cx="150" cy="150" r="99" /></svg>',
  );
  await paper.close();
  await page.reload();

  await card(page).getByRole("button", { name: "Answer from a PDF" }).click();
  const choice = card(page).getByRole("group", { name: /^Answer from up to/ });
  // One with no text to read says why, and isn't chosen.
  await choice.getByLabel("Scan").click();
  await expect(choice.getByRole("status")).toContainText(/scan|text/);
  await expect(choice.getByLabel("Scan")).not.toBeChecked();
  await choice.getByLabel("Field notes").check();
  await expect(
    card(page).getByRole("button", { name: "From 1 PDF" }),
  ).toBeVisible();
  await expect(choice.getByText("Checking that it can be read…")).toHaveCount(
    0,
  );
  await expect(choice.getByLabel("Field notes")).toBeChecked();
  await page.screenshot({ path: test.info().outputPath("choice.png") });

  await card(page)
    .getByRole("textbox", { name: "Ask a question about this" })
    .fill("How long did the lahar take to cool?");
  await card(page).getByRole("button", { name: "Ask", exact: true }).click();
  const answer = card(page).locator(".text > section").nth(1);
  await expect(answer.getByText("Personal", { exact: true })).toBeVisible();
  // The choice was for that question only, and is out of the way of the answer.
  await expect(choice).toHaveCount(0);
  await expect(
    card(page).getByRole("button", { name: "Answer from a PDF" }),
  ).toBeVisible();

  await answer
    .getByRole("button", { name: /^PDFs kept with this journey passage/ })
    .first()
    .click();
  const note = answer.getByRole("complementary");
  await expect(note).toContainText("Field notes, Page 1");
  await expect(
    note.getByRole("link", { name: "Open the PDF at this page" }),
  ).toHaveAttribute(
    "href",
    /^\/api\/journeys\/[^/]+\/assets\/[^/]+\/file#page=1$/,
  );
  await page.screenshot({ path: test.info().outputPath("cited.png") });

  const { link } = await (await page.request.put(`${base}/public`)).json();
  const visitor = await browser.newPage();
  await visitor.goto(link);
  await expect(card(visitor).getByRole("status")).toHaveText("Reading");
  await expect(card(visitor).locator(".text > section")).toHaveCount(1);

  // Shown there by its owner, it says that a PDF was drawn on, and not which.
  await page.keyboard.press("Escape");
  await answer.getByRole("button", { name: "Make public" }).click();
  await expect(
    answer.getByRole("button", { name: "Make personal" }),
  ).toBeVisible();
  await visitor.reload();
  await expect(card(visitor).locator(".text > section")).toHaveCount(2);
  await expect(card(visitor)).toContainText("A PDF kept with this journey");
  await expect(card(visitor)).not.toContainText("Field notes");
  await expect(
    card(visitor).getByRole("link", { name: "Open the PDF at this page" }),
  ).toHaveCount(0);
  await visitor.close();
});
