import { expect, test, type Page } from "@playwright/test";

// The journey that comes with Lapillos and explains it (docs/example). The scripted model writes what is explored in it,
// from made-up pages (see playwright.config.ts).

const card = (page: Page) => page.locator('article.card[aria-hidden="false"]');

test("the example journey opens as a copy to read and explore", async ({
  page,
}) => {
  await page.emulateMedia({ reducedMotion: "reduce" });
  await page.goto("/");
  await page.getByRole("button", { name: "Try the example journey" }).click();

  await expect(card(page).locator("h1")).toHaveText("Lapillos");
  await expect(card(page)).toContainText("Claude Code");
  await card(page)
    .getByRole("tab", { name: /^Assets/ })
    .click();
  await expect(card(page).locator("img").first()).toBeVisible();

  // What it leaves to explore is written from Lapillos's documentation, and cites it.
  const id = /\/journeys\/([\w-]+)/.exec(page.url())![1];
  const { concepts } = await (
    await page.request.get(`/api/journeys/${id}`)
  ).json();
  const from = concepts.find(
    (c: { name: string }) => c.name === "Running Lapillos",
  );
  await page.goto(`/journeys/${id}?concept=${from.id}`);
  await page
    .getByRole("button", { name: /^Deploying on Fly behind Cloudflare/ })
    .click();
  await expect(card(page).locator("h1")).toHaveText(
    "Deploying on Fly behind Cloudflare",
  );
  await expect(card(page).getByRole("status")).toHaveText("Reading");
  await card(page)
    .getByRole("tab", { name: /^Sources/ })
    .click();
  await expect(card(page)).toContainText("github.com");
});
