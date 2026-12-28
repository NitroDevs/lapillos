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
