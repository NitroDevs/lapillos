import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Page } from "@playwright/test";

// axe checks each page against WCAG 2.1 AA as it is drawn, with the scripted model (see playwright.config.ts). Only
// what a reader would meet first is checked: the start page, the library, and a Concept open on the map.

const unique = () => `x${Date.now().toString(36)}`;
const card = (page: Page) => page.locator('article.card[aria-hidden="false"]');

/** Fails on anything axe calls serious or critical, naming each rule and where it was broken. */
async function expectAccessible(page: Page) {
  // Text fading in reads as faint: check what stays once everything has settled.
  await page.waitForFunction(() =>
    document
      .getAnimations()
      .every(
        (a) =>
          a.playState !== "running" ||
          a.effect?.getTiming().iterations === Infinity,
      ),
  );
  const { violations } = await new AxeBuilder({ page })
    .withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa"])
    .analyze();
  const serious = violations
    .filter((v) => v.impact === "serious" || v.impact === "critical")
    .map(
      (v) => `${v.id}: ${v.nodes.map((n) => n.target.join(" ")).join(", ")}`,
    );
  expect(serious).toEqual([]);
}

test("the start page, the library and an open Concept pass axe", async ({
  page,
}) => {
  await page.goto("/");
  await expect(page.getByLabel("What are you curious about?")).toBeVisible();
  await expectAccessible(page);

  const concept = `Andesite ${unique()}`;
  await page.getByLabel("What are you curious about?").fill(concept);
  await page.getByRole("button", { name: "Explore", exact: true }).click();
  await expect(card(page).getByRole("status")).toHaveText("Reading");
  await expectAccessible(page);

  // The whole map, with each Concept's age shown, which tints the stones.
  await page.keyboard.press("Escape");
  await page.keyboard.press("a");
  await expectAccessible(page);

  await page.goto("/journeys");
  await expect(
    page.getByRole("heading", { name: "Your journeys" }),
  ).toBeVisible();
  await expectAccessible(page);
});

test("closing a Concept's card puts the keyboard back on its stone", async ({
  page,
}) => {
  const concept = `Rhyolite ${unique()}`;
  await page.goto("/");
  await page.getByLabel("What are you curious about?").fill(concept);
  await page.getByRole("button", { name: "Explore", exact: true }).click();
  await expect(card(page).getByRole("status")).toHaveText("Reading");

  await page.keyboard.press("Escape");
  await expect(card(page)).toHaveCount(0);
  const stone = page.getByRole("button", { name: new RegExp(`^${concept}`) });
  await expect(stone).toBeFocused();

  // And Enter opens it again from there.
  await page.keyboard.press("Enter");
  await expect(card(page).getByRole("heading", { level: 1 })).toHaveText(
    concept,
  );
});
