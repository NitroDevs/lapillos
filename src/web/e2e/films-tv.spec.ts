import { expect, test, type Page } from "@playwright/test";
import { turnTo } from "./card";

// Films and TV as a Source, from a few made-up films, shows and people: nothing is asked of Wikidata or TVmaze.
// The scripted model cites only the first record, which is Wikidata's: citations.test.mjs checks TVmaze's link.

const card = (page: Page) => page.locator('article.card[aria-hidden="false"]');
const sources = (page: Page) =>
  card(page).getByRole("region", { name: "Sources" });

async function explore(page: Page, topic: string) {
  await page.goto("/");
  await page.locator(".source-picker summary").click();
  await page.getByLabel(/^Use films and TV data/).check();
  await page.getByLabel("What are you curious about?").fill(topic);
  await page.getByRole("button", { name: "Explore", exact: true }).click();
  await expect(card(page).getByRole("status")).toHaveText("Reading");
}

test("a topic draws on films and TV data, and each citation links to its record and is credited", async ({
  page,
}) => {
  await page.goto("/");
  await page.locator(".source-picker summary").click();
  await expect(
    page.getByText("Facts, not plots: tick Wikipedia too for a film's story."),
  ).toBeVisible();

  await explore(page, "Film noir");
  await card(page)
    .getByRole("button", { name: /^Films and TV data passage/ })
    .first()
    .click();
  const note = card(page).getByRole("complementary");
  await expect(note.locator(".record").getByRole("row").first()).toBeVisible();
  await expect(
    note.getByRole("link", { name: "Open on Wikidata" }),
  ).toHaveAttribute("href", /^https:\/\/www\.wikidata\.org\//);
  await turnTo(card(page), "Sources");
  await expect(sources(page)).toContainText(
    "Data from Wikidata (CC0) and TVmaze (CC BY-SA 4.0).",
  );
});

test("search distinguishes a film from a show and follows its director", async ({
  page,
}) => {
  await page.goto("/");
  await page.locator(".source-picker summary").click();
  await page
    .getByRole("button", { name: "Start from something in films and TV data" })
    .click();
  const dialog = page.getByRole("dialog");
  const query = dialog.getByRole("searchbox");
  await query.fill("No such film");
  await query.press("Enter");
  await expect(dialog).toContainText("Nothing found");
  await query.fill("Harbor Lights");
  await dialog.getByRole("button", { name: "Search", exact: true }).click();
  await expect(dialog.getByRole("listitem")).toHaveCount(2);
  const film = dialog.getByRole("listitem").filter({ hasText: "1961" });
  await expect(
    film.getByRole("link", { name: "Open on Wikidata" }),
  ).toBeVisible();
  const exploreFilm = film.getByRole("button");
  await page.route(
    "**/api/journeys",
    (route) =>
      route.fulfill({
        status: 503,
        json: { code: "sourceUnavailable", message: "Try again later." },
      }),
    { times: 1 },
  );
  await exploreFilm.click();
  await expect(dialog.getByRole("alert")).toHaveText("Try again later.");
  await exploreFilm.click();
  await expect(card(page).getByRole("heading", { level: 1 })).toHaveText(
    "Harbor Lights (1961 film)",
  );
  await page
    .getByRole("button", { name: /^Tomas Reyes/ })
    .first()
    .click();
  await expect(card(page).getByRole("heading", { level: 1 })).toHaveText(
    "Tomas Reyes",
  );
  await expect(card(page).getByRole("status")).toHaveText("Reading");
  const id = /\/journeys\/([\w-]+)/.exec(page.url())![1];
  const file = await (
    await page.request.get(`/api/journeys/${id}/export`)
  ).json();
  expect(file.concepts).toContainEqual(
    expect.objectContaining({
      name: "Tomas Reyes",
      anchor: { sourceId: "films-tv", itemKey: "wikidata:Q900000000006" },
    }),
  );
});
