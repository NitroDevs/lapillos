import { expect, test, type Page } from "@playwright/test";
import { turnTo } from "./card";

// Plex as a Source, read from a small made-up server: three libraries (Films, Music, Home videos), Simon & Garfunkel
// with one album, Bookends.

const card = (page: Page) => page.locator('article.card[aria-hidden="false"]');
const startFrom = (page: Page) =>
  page.getByRole("dialog", { name: "Start from your Plex library" });

test("the start page offers the Plex library, says what it reads, and shows an admin how it was read", async ({
  page,
}) => {
  await page.goto("/");
  await page.locator(".source-picker summary").click();
  await expect(page.getByLabel(/^Use my Plex library/)).toBeVisible();
  await expect(
    page.getByText("Titles and summaries only, never what you watched."),
  ).toBeVisible();
  await expect(
    page.getByRole("status").filter({ hasText: /^Plex:/ }),
  ).toContainText("Plex: read 3 libraries, 6 items");
  await expect(page.getByRole("button", { name: "Read again" })).toBeVisible();
});

test("a journey starts from an album in the Plex library, and cites it as a Record that opens in Plex", async ({
  page,
}) => {
  await page.goto("/");
  await page.locator(".source-picker summary").click();
  await page
    .getByRole("button", { name: "Start from something in your Plex library" })
    .click();
  const dialog = startFrom(page);
  await expect(
    dialog.getByRole("list", { name: "Your Plex library" }),
  ).toBeVisible();

  // Down through a library and an artist, and back up by the trail.
  await dialog.getByRole("button", { name: "Open Music" }).click();
  await dialog.getByRole("button", { name: "Open Simon & Garfunkel" }).click();
  await expect(
    dialog.getByRole("list", { name: "In Simon & Garfunkel" }),
  ).toContainText("1968, Folk");
  await expect(
    dialog.getByRole("link", { name: "Open in Plex" }).first(),
  ).toHaveAttribute("href", /^https:\/\/app\.plex\.tv\/desktop#!\/server\//);
  await dialog.getByRole("button", { name: "Music", exact: true }).click();
  await expect(dialog.getByRole("list", { name: "In Music" })).toBeVisible();
  await dialog.getByRole("button", { name: "Open Simon & Garfunkel" }).click();
  await dialog.getByRole("button", { name: "Explore Bookends" }).click();

  await expect(
    card(page).getByRole("heading", { name: "Bookends", exact: true }),
  ).toBeVisible();
  await expect(card(page).getByRole("status")).toHaveText("Reading");
  await turnTo(card(page), "Sources");
  const sources = card(page).getByRole("region", { name: "Sources" });
  await expect(sources).toContainText(
    "Simon & Garfunkel, 1968, your Plex library",
  );
  await expect(sources).toContainText(
    "Quoted from your Plex library for your own reading.",
  );

  // Its passage is a small table, with the summary below, and a link named for Plex, never its address.
  await sources.locator("summary").first().click();
  const record = sources.locator(".record").first();
  await expect(record.getByRole("rowheader", { name: "Year" })).toBeVisible();
  await expect(record.getByRole("cell", { name: "1968" })).toBeVisible();
  await expect(record.locator("p")).toHaveText(
    "The duo's fourth studio album.",
  );
  await expect(
    sources.getByRole("link", { name: "Open in Plex" }),
  ).toHaveAttribute("href", /^https:\/\/app\.plex\.tv\//);
  await expect(sources).not.toContainText("app.plex.tv");
});
