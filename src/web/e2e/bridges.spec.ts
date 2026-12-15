import { expect, test, type Page } from "@playwright/test";

// Loose topics wait in a tray beside the map until a Bridge joins them to it. The scripted model bridges through
// its volcano topics, with "leads to" on every hop, and finds no bridge to a name with "nowhere" in it.

const unique = () => `x${Date.now().toString(36)}`;
const card = (page: Page) => page.locator('article.card[aria-hidden="false"]');
const tray = (page: Page) => page.getByRole("region", { name: "Loose topics" });

async function startJourney(page: Page, concept: string) {
  await page.goto("/");
  await page.getByLabel("What are you curious about?").fill(concept);
  await page.getByRole("button", { name: "Explore", exact: true }).click();
  await expect(card(page).getByRole("status")).toHaveText("Reading");
}

async function addLoose(page: Page, name: string) {
  await tray(page).getByRole("button", { name: "New topic" }).click();
  await tray(page).getByLabel("Name of the topic").fill(name);
  await tray(page).getByLabel("Name of the topic").press("Enter");
}

test("a Loose topic is bridged to the map, and goes back to the tray when the Bridge is removed", async ({
  page,
}) => {
  await startJourney(page, `Magma ${unique()}`);

  // While a card is open the tray folds to its title.
  await expect(tray(page)).toHaveCount(0);
  await page.getByRole("button", { name: /^Loose topics/ }).click();
  await expect(tray(page)).toBeVisible();
  await page.keyboard.press("Escape");

  const name = `Jazz harmony ${unique()}`;
  await addLoose(page, name);
  await expect(tray(page).getByText(name)).toBeVisible();

  // Adding it opens where to start from and how far to reach; the far reach asks for more stones.
  await tray(page).locator("label", { hasText: "Far" }).click();
  await tray(page).getByRole("button", { name: "Bridge it" }).click();

  // The Bridge grows onto the map, ending at the Loose topic, and the tray lets it go.
  const end = page.locator(".stone", { hasText: name });
  await expect(end).toBeVisible();
  await expect(tray(page).getByText(name)).toHaveCount(0);
  await expect(page.locator(".hop-label").first()).toHaveText("leads to");
  const bar = page.getByRole("region", { name: "Bridge", exact: true });
  await expect(bar).toContainText(`to ${name}`);

  // Try another replaces it in place.
  const before = await page.locator(".stone[data-bridge]").count();
  await bar.getByRole("button", { name: "Try another" }).click();
  await expect(end).toBeVisible();
  await expect(page.locator(".stone[data-bridge]")).toHaveCount(before);

  // Removing it takes its stones away and puts the Loose topic back in the tray, leaving the map showing.
  await bar.getByRole("button", { name: "Remove bridge" }).click();
  await expect(page.locator(".stone[data-bridge]")).toHaveCount(0);
  await expect(tray(page).getByText(name)).toBeVisible();
  await expect(card(page)).toHaveCount(0);

  // It stays in the tray after a reload, and can be taken out of it.
  await page.reload();
  await expect(card(page).getByRole("status")).toHaveText("Reading");
  await page.getByRole("button", { name: /^Loose topics/ }).click();
  await tray(page)
    .getByRole("button", { name: `Remove ${name} from the tray` })
    .click();
  await expect(tray(page).getByText(name)).toHaveCount(0);
});

test("when there is no bridge, the tray says so and offers to reach further", async ({
  page,
}) => {
  await startJourney(page, `Basalt ${unique()}`);
  await page.keyboard.press("Escape");

  const name = `Road to nowhere ${unique()}`;
  await addLoose(page, name);
  await tray(page).locator("label", { hasText: "Close" }).click();
  await tray(page).getByRole("button", { name: "Bridge it" }).click();

  await expect(tray(page).getByRole("alert")).toContainText(
    "It might be found further away, or from another stone.",
  );
  await expect(page.locator(".stone[data-bridge]")).toHaveCount(0);

  // Reaching further asks again at once; at the far reach, only another stone is left to suggest.
  await tray(page).getByRole("button", { name: "Reach further" }).click();
  await expect(tray(page).getByRole("alert")).toBeVisible();
  await tray(page).getByRole("button", { name: "Reach further" }).click();
  await expect(tray(page).getByRole("alert")).toContainText(
    "It might be found from another stone.",
  );
  await expect(
    tray(page).getByRole("button", { name: "Reach further" }),
  ).toHaveCount(0);
});
