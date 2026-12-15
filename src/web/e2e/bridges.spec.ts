import { expect, test, type Page } from "@playwright/test";

// Build a bridge: topics named apart from the map wait in a panel beside it until a Bridge joins them to it. The
// scripted model bridges through its volcano topics, with "leads to" on every hop, and finds no bridge to a name with
// "nowhere" in it.

const unique = () => `x${Date.now().toString(36)}`;
const card = (page: Page) => page.locator('article.card[aria-hidden="false"]');
const panel = (page: Page) =>
  page.getByRole("complementary", { name: /^Build a bridge/ });
const topics = (page: Page) =>
  panel(page).getByRole("tabpanel", { name: /^Topics/ });

async function startJourney(page: Page, concept: string) {
  await page.goto("/");
  await page.getByLabel("What are you curious about?").fill(concept);
  await page.getByRole("button", { name: "Explore", exact: true }).click();
  await expect(card(page).getByRole("status")).toHaveText("Reading");
}

const openPanel = (page: Page) =>
  page.getByRole("button", { name: /^Build a bridge/ }).click();

async function addLoose(page: Page, name: string) {
  await panel(page).getByRole("tab", { name: "New topic" }).click();
  await panel(page)
    .getByRole("textbox", { name: "Topic", exact: true })
    .fill(name);
  await panel(page)
    .getByRole("textbox", { name: "Topic", exact: true })
    .press("Enter");
}

test("a topic is bridged to the map, and goes back to Build a bridge when the Bridge is removed", async ({
  page,
}) => {
  await startJourney(page, `Magma ${unique()}`);

  // It opens beside the open card, as the Chat does, on the New topic tab while there are no topics.
  await openPanel(page);
  await expect(panel(page)).toBeVisible();
  await expect(card(page)).toBeVisible();
  await expect(
    panel(page).getByRole("tab", { name: "New topic" }),
  ).toHaveAttribute("aria-selected", "true");
  await expect(
    panel(page).getByRole("textbox", { name: "Topic", exact: true }),
  ).toBeFocused();

  const name = `Jazz harmony ${unique()}`;
  await addLoose(page, name);

  // Adding it goes to the Topics tab, at where to start from and how far to reach; far asks for more stones.
  await expect(
    panel(page).getByRole("tab", { name: "Topics (1)" }),
  ).toHaveAttribute("aria-selected", "true");
  await expect(topics(page).getByText(name)).toBeVisible();
  await topics(page).locator("label", { hasText: "Far" }).click();
  await topics(page).getByRole("button", { name: "Bridge it" }).click();

  // The panel closes, and the Bridge grows across the whole map, ending at the topic, which leaves the list.
  const end = page.locator(".stone", { hasText: name });
  await expect(end).toBeVisible();
  await expect(panel(page)).toHaveCount(0);
  await expect(page.locator(".hop-label").first()).toHaveText("leads to");
  const bar = page.getByRole("region", { name: "Bridge", exact: true });
  await expect(bar).toContainText(`to ${name}`);

  // Try another replaces it in place.
  const before = await page.locator(".stone[data-bridge]").count();
  await bar.getByRole("button", { name: "Try another" }).click();
  await expect(end).toBeVisible();
  await expect(page.locator(".stone[data-bridge]")).toHaveCount(before);

  // Removing it takes its stones away and puts the topic back in the list, leaving the map showing.
  await bar.getByRole("button", { name: "Remove bridge" }).click();
  await expect(page.locator(".stone[data-bridge]")).toHaveCount(0);
  await expect(card(page)).toHaveCount(0);
  await openPanel(page);
  await expect(topics(page).getByText(name)).toBeVisible();

  // Escape closes the panel from within it. The topic is kept after a reload, and can be removed.
  await panel(page)
    .getByRole("tab", { name: /^Topics/ })
    .focus();
  await page.keyboard.press("Escape");
  await expect(panel(page)).toHaveCount(0);
  await page.reload();
  await expect(card(page).getByRole("status")).toHaveText("Reading");
  await openPanel(page);
  await topics(page)
    .getByRole("button", { name: `Remove ${name}` })
    .click();
  await expect(topics(page).getByText(name)).toHaveCount(0);
});

test("when there is no bridge, it says so and offers to reach further", async ({
  page,
}) => {
  await startJourney(page, `Basalt ${unique()}`);
  await openPanel(page);

  const name = `Road to nowhere ${unique()}`;
  await addLoose(page, name);
  await topics(page).locator("label", { hasText: "Close" }).click();
  await topics(page).getByRole("button", { name: "Bridge it" }).click();

  await expect(topics(page).getByRole("alert")).toContainText(
    "It might be found further away, or from another stone.",
  );
  await expect(page.locator(".stone[data-bridge]")).toHaveCount(0);

  // Reaching further asks again at once; at the far reach, only another stone is left to suggest.
  await topics(page).getByRole("button", { name: "Reach further" }).click();
  await expect(topics(page).getByRole("alert")).toBeVisible();
  await topics(page).getByRole("button", { name: "Reach further" }).click();
  await expect(topics(page).getByRole("alert")).toContainText(
    "It might be found from another stone.",
  );
  await expect(
    topics(page).getByRole("button", { name: "Reach further" }),
  ).toHaveCount(0);
});

test("exploring any stone of a Bridge cements it: its stones become ordinary topics, with no bar", async ({
  page,
}) => {
  await startJourney(page, `Gneiss ${unique()}`);
  await openPanel(page);
  const name = `Tea ceremony ${unique()}`;
  await addLoose(page, name);
  await topics(page).locator("label", { hasText: "Far" }).click();
  await topics(page).getByRole("button", { name: "Bridge it" }).click();
  await expect(page.locator(".stone", { hasText: name })).toBeVisible();
  await expect(
    page.getByRole("region", { name: "Bridge", exact: true }),
  ).toBeVisible();

  // Explore the Bridge's second stone.
  const stones = page.locator(".stone[data-bridge]");
  await expect(stones).not.toHaveCount(0);
  await stones.nth(1).click();
  await expect(card(page).getByRole("status")).toHaveText("Reading");
  await page.keyboard.press("Escape");

  await expect(page.locator(".stone[data-bridge]")).toHaveCount(0);
  await expect(page.locator(".branch[data-bridge]")).toHaveCount(0);
  await expect(page.locator(".hop-label:not([data-gone])")).toHaveCount(0);
  await page.locator(".stone", { hasText: name }).hover();
  await expect(
    page.getByRole("region", { name: "Bridge", exact: true }),
  ).toHaveCount(0);
});

test("a Bridge another tab has cemented can't be removed: the bar says why, and keeps no buttons", async ({
  page,
  context,
}) => {
  await startJourney(page, `Basalt ${unique()}`);
  await openPanel(page);
  const name = `Tea ceremony ${unique()}`;
  await addLoose(page, name);
  await topics(page).locator("label", { hasText: "Far" }).click();
  await topics(page).getByRole("button", { name: "Bridge it" }).click();
  const bar = page.getByRole("region", { name: "Bridge", exact: true });
  await expect(bar).toBeVisible();

  // Meanwhile, another tab explores one of its stones.
  const other = await context.newPage();
  await other.goto(page.url());
  await other.locator(".stone[data-bridge]").first().click();
  await expect(card(other).getByRole("status")).toHaveText("Reading");
  await other.close();

  await bar.getByRole("button", { name: "Remove bridge" }).click();
  await expect(bar).toContainText(
    "This bridge is part of the map now: delete one of its topics to take it away.",
  );
  await expect(bar.getByRole("button", { name: "Remove bridge" })).toHaveCount(
    0,
  );
  await expect(page.locator(".stone[data-bridge]")).toHaveCount(0);
  await bar.getByRole("button", { name: /^Close/ }).click();
  await expect(bar).toHaveCount(0);
});
