import { expect, test, type Page } from "@playwright/test";
import { chooseInTopic, openTopicMenu } from "./card";

// Archiving, a journey's goal, deleting a Concept, other names, sound and film, default Sources and trusted Sources,
// from the page's side. The scripted model gives each Concept one other name, its own with "ite" added, and the scripted
// Wikipedia a recording with each article.

const unique = () => `x${Date.now().toString(36)}`;
const menu = (page: Page) => page.getByRole("list", { name: "Journey" });
const card = (page: Page) => page.locator('article.card[aria-hidden="false"]');

async function startJourney(page: Page, concept: string, goal?: string) {
  await page.goto("/");
  await page.getByLabel("What are you curious about?").fill(concept);
  if (goal) {
    await page
      .getByLabel("What do you want this journey to help you understand?")
      .fill(goal);
  }
  await page.getByRole("button", { name: "Explore", exact: true }).click();
  await expect(card(page).getByRole("status")).toHaveText("Reading");
}

async function choose(page: Page, item: string) {
  await page.getByRole("button", { name: "Journey", exact: true }).click();
  await menu(page).getByText(item, { exact: true }).click();
}

test("the owner renames the Start without changing the journey link", async ({
  page,
}) => {
  await startJourney(page, `Lava ${unique()}`);
  const url = page.url();
  const name = `Molten rock ${unique()}`;
  await choose(page, "Rename…");
  const dialog = page.getByRole("dialog", { name: "Rename journey" });
  await dialog.getByLabel("Journey name").fill(name);
  await dialog.getByRole("button", { name: "Save" }).click();
  await expect(page).toHaveTitle(`${name} · Lapillos`);
  await expect(page).toHaveURL(url);
  await page.reload();
  await expect(page).toHaveTitle(`${name} · Lapillos`);
  await expect(
    card(page).getByText(name, { exact: true }).first(),
  ).toBeVisible();
});

test("a goal given at the start shows on the map, and its owner changes or clears it", async ({
  page,
}) => {
  await startJourney(page, `Lava ${unique()}`, "Understand how lava flows");
  await expect(page.getByText("Goal: Understand how lava flows")).toBeVisible();

  await choose(page, "Change goal…");
  const dialog = page.getByRole("dialog", { name: "Change goal" });
  await expect(
    dialog.getByText("This shapes what is written from now on."),
  ).toBeVisible();
  await dialog
    .getByLabel("What do you want this journey to help you understand?")
    .fill("Understand why some lava is runny");
  await dialog.getByRole("button", { name: "Save" }).click();
  await expect(
    page.getByText("Goal: Understand why some lava is runny"),
  ).toBeVisible();

  // Kept by the server.
  await page.reload();
  await expect(
    page.getByText("Goal: Understand why some lava is runny"),
  ).toBeVisible();

  await choose(page, "Change goal…");
  await page.getByRole("button", { name: "Clear goal" }).click();
  await expect(page.getByText(/^Goal:/)).toHaveCount(0);
  await page.getByRole("button", { name: "Journey", exact: true }).click();
  await expect(
    menu(page).getByText("Set goal…", { exact: true }),
  ).toBeVisible();
});

test("an archived journey leaves the main list, is found by search, and comes back", async ({
  page,
}) => {
  const name = `Obsidian ${unique()}`;
  await startJourney(page, name);
  await choose(page, "Archive journey");
  await expect(page.getByText("Archived.")).toBeVisible();

  await page.goto("/journeys");
  const shelves = page.locator(".shelves");
  await expect(shelves.getByText(name, { exact: true })).toHaveCount(0);
  await page.getByRole("button", { name: /^Archived \(\d+\)$/ }).click();
  await expect(
    page.getByRole("heading", { name: "Archived journeys" }),
  ).toBeVisible();
  await expect(shelves.getByText(name, { exact: true })).toBeVisible();

  // Found by its other name, and marked as archived.
  await page
    .getByLabel("Search your journeys and those shared with you")
    .fill(`${name}ite`);
  const found = page
    .getByRole("list", { name: "Concepts found" })
    .getByRole("listitem")
    .first();
  await expect(found.getByText(`also called ${name}ite`)).toBeVisible();
  await expect(found.getByText("Archived", { exact: true })).toBeVisible();
  await page
    .getByLabel("Search your journeys and those shared with you")
    .fill("");

  await page.getByRole("button", { name: `Bring back ${name}` }).click();
  await expect(shelves.getByText(name, { exact: true })).toHaveCount(0);
  await page.getByRole("button", { name: "Mine" }).click();
  await expect(shelves.getByText(name, { exact: true })).toBeVisible();
});

test("the map's owner deletes a Concept with its branch, after being asked", async ({
  page,
}) => {
  const name = `Ash fall ${unique()}`;
  await startJourney(page, name);
  const heading = card(page).getByRole("heading", { level: 1 });
  /** The stones named exactly so. */
  const stonesNamed = (concept: string) =>
    page.locator(".stone .name").getByText(concept, { exact: true });

  // A Related Topic, from its stone.
  const topics = page.locator(".face.topic");
  const first = (await topics.first().locator(".name").textContent())!;
  await page.getByRole("button", { name: `Delete ${first}…` }).click();
  const asked = page.getByRole("dialog", {
    name: `Delete “${first}” for good?`,
  });
  await expect(
    asked.getByText("This Related Topic hasn’t been explored."),
  ).toBeVisible();
  await asked.getByRole("button", { name: "Delete", exact: true }).click();
  await expect(stonesNamed(first)).toHaveCount(0);

  // An explored one, from its card, with what grew from it.
  const second = (await topics.first().locator(".name").textContent())!;
  await topics.first().click();
  await expect(heading).toHaveText(second);
  await expect(card(page).getByRole("status")).toHaveText("Reading");
  await chooseInTopic(card(page), "Delete…");
  const branch = page.getByRole("dialog", {
    name: `Delete “${second}” for good?`,
  });
  await expect(
    branch.getByText(/concepts? that grew from it go too/),
  ).toBeVisible();
  await branch.getByRole("button", { name: "Delete", exact: true }).click();
  await expect(heading).toHaveText(name);
  await expect(stonesNamed(second)).toHaveCount(0);

  // The starting Concept goes only with the journey.
  await openTopicMenu(card(page));
  await expect(card(page).getByRole("button", { name: "Delete…" })).toHaveCount(
    0,
  );
});

test("an explored Concept shows its other names, and its sound with a credit", async ({
  page,
}) => {
  const name = `Scoria ${unique()}`;
  await page.goto("/");
  await page.getByLabel("What are you curious about?").fill(name);
  await page.locator(".source-picker summary").click();
  await page.getByLabel(/Use Wikipedia/).check();
  await page.getByRole("button", { name: "Explore", exact: true }).click();
  await expect(card(page).getByRole("status")).toHaveText("Reading");

  const sound = card(page).getByRole("list", {
    name: "Sound, film and documents",
  });
  await expect(sound.locator("audio")).toHaveAttribute("src", /Scripted\.ogg$/);
  await expect(sound.locator("audio")).toHaveAttribute("preload", "none");
  await expect(sound.getByRole("link", { name: "Sound" })).toBeVisible();
  await expect(
    sound.getByText("by The scripted recordist, CC BY-SA 4.0"),
  ).toBeVisible();

  // Other names are given as the Concept is written, so they show once the map is read again.
  await page.reload();
  await expect(card(page).getByText(`Also called ${name}ite`)).toBeVisible();
});

test("the start page ticks the reader's default Sources, and saves the ticks as defaults", async ({
  page,
}) => {
  // The server's answers stand in for the one Person's defaults, which every other test shares.
  let saved: string[] | null = null;
  await page.route("**/api/sources", async (route) => {
    const response = await route.fetch();
    const sources = await response.json();
    await route.fulfill({ response, json: { ...sources, defaults: saved } });
  });
  await page.route("**/api/me/default-sources", async (route) => {
    saved = route.request().postDataJSON().sources;
    await route.fulfill({ json: { defaults: saved } });
  });

  await page.goto("/");
  await page.locator(".source-picker summary").click();
  const wikipedia = page.getByLabel(/Use Wikipedia/);
  await expect(wikipedia).not.toBeChecked();
  await expect(
    page.getByRole("button", { name: "Make these my defaults" }),
  ).toHaveCount(0);
  await wikipedia.check();
  await page.getByRole("button", { name: "Make these my defaults" }).click();
  await expect(page.getByText("Saved as your defaults")).toBeVisible();
  expect(saved).toEqual(["wikipedia"]);

  // A new browser would tick them too.
  await page.evaluate(() => localStorage.clear());
  await page.reload();
  await page.locator(".source-picker summary").click();
  await expect(page.getByLabel(/Use Wikipedia/)).toBeChecked();
  await expect(
    page.getByRole("button", { name: "Make these my defaults" }),
  ).toHaveCount(0);
  await page.getByLabel(/Use Wikipedia/).uncheck();
  await expect(
    page.getByRole("button", { name: "Make these my defaults" }),
  ).toBeVisible();
});

test("trusted websites say what they include, and that text starts later", async ({
  page,
}) => {
  const sites = [
    "britannica.com",
    "usgs.gov",
    "nasa.gov",
    "noaa.gov",
    "si.edu",
    "openstax.org",
    "quantamagazine.org",
    "ourworldindata.org",
    "plato.stanford.edu",
  ];
  await page.route("**/api/sources", async (route) => {
    const response = await route.fetch();
    const sources = await response.json();
    await route.fulfill({
      response,
      json: {
        ...sources,
        sources: [
          ...sources.sources,
          { id: "websites", name: "Trusted websites", includes: sites },
        ],
      },
    });
  });

  await page.goto("/");
  await page.locator(".source-picker summary").click();
  await expect(page.getByLabel(/Use trusted websites/)).toBeVisible();
  await expect(page.getByText("britannica.com, usgs.gov and")).toBeVisible();
  await expect(
    page.getByText("Text starts a few seconds later."),
  ).toBeVisible();
  await page.getByRole("button", { name: "Show all 9" }).click();
  await expect(page.getByText(sites.join(", "))).toBeVisible();
});

test("the Menu ends with the notes of the release the app was built from", async ({
  page,
}) => {
  await page.goto("/");
  await page.getByRole("button", { name: "Menu" }).click();
  const link = page
    .getByRole("list", { name: "Menu" })
    .getByRole("listitem")
    .last()
    .getByRole("link");
  // Built from a checkout without its tags, as in GitHub Actions, it links to every release.
  await expect(link).toHaveText(/^(v\d[\d.]+: what.s new|Releases)$/);
  await expect(link).toHaveAttribute(
    "href",
    /^https:\/\/github\.com\/NitroDevs\/lapillos\/releases(\/tag\/v[\d.]+)?$/,
  );
  await expect(link).toHaveAttribute("target", "_blank");
});

test("a journey that starts while one of the app's pages is open is shown", async ({
  page,
}) => {
  let answer = () => {};
  const waiting = new Promise<void>((resolve) => (answer = resolve));
  await page.route("**/api/journeys", async (route) => {
    if (route.request().method() === "POST") await waiting;
    await route.continue();
  });
  const name = `Tuff ${unique()}`;
  await page.goto("/");
  await page.getByLabel("What are you curious about?").fill(name);
  const asked = page.waitForRequest(
    (r) => r.method() === "POST" && r.url().endsWith("/api/journeys"),
  );
  await page.getByRole("button", { name: "Explore", exact: true }).click();
  await asked;
  await page.getByRole("button", { name: "Menu", exact: true }).click();
  await page.getByRole("link", { name: "Costs", exact: true }).click();
  await expect(page.getByRole("heading", { level: 1 })).toHaveText("Costs");
  // Choosing the page already open changes nothing, and leaves the focus on the Menu.
  const menu = page.getByRole("button", { name: "Menu", exact: true });
  await menu.click();
  await page
    .getByRole("list", { name: "Menu" })
    .getByRole("link", { name: "Costs", exact: true })
    .click();
  await expect(menu).toBeFocused();
  answer();
  await expect(page).toHaveURL(/\/journeys\//);
  await expect(page.locator(".app-page")).toHaveCount(0);
  await expect(page.locator('article.card[aria-hidden="false"]')).toContainText(
    name,
  );
});
