import { expect, test, type Page } from "@playwright/test";
import { chooseInTopic, openTopicMenu } from "./card";

// The scripted model writes the same text each time, so a text written afresh reads as it did. What changes is the list
// of versions, and which one shows.

const unique = () => `x${Date.now().toString(36)}`;

const card = (page: Page) => page.locator('article.card[aria-hidden="false"]');

test("a Concept written afresh keeps the text it had, which can be brought back", async ({
  page,
}) => {
  const concept = `Scoria ${unique()}`;
  await page.goto("/");
  await page.getByLabel("What are you curious about?").fill(concept);
  await page.getByRole("button", { name: "Explore", exact: true }).click();
  await expect(card(page)).toContainText(
    `${concept} is explained here by the scripted model`,
  );
  await card(page).getByRole("button", { name: "Tell me more" }).click();
  await expect(
    card(page).getByRole("heading", { name: `More about ${concept}` }),
  ).toBeVisible();
  // Which model wrote it, to tell whether it is worth writing afresh.
  await expect(card(page).locator(".written")).toContainText(
    /by Scripted( spare)? · scripted/,
  );

  const versions = card(page).locator(".versions");
  await expect(
    versions.getByRole("button", { name: /earlier version/ }),
  ).toHaveCount(0);
  await chooseInTopic(card(page), "Write afresh");
  // Too quick with the scripted model to be sure of seeing "Writing afresh: part 1 of 2".
  await openTopicMenu(card(page));
  await expect(
    card(page).getByRole("button", { name: "Write afresh" }),
  ).toBeEnabled();
  await page.keyboard.press("Escape");
  await expect(card(page).getByRole("alert")).toHaveCount(0);
  // The line under its name on the map is written again with it.
  await expect(
    page.getByText(`A scripted summary of ${concept}, written afresh.`).first(),
  ).toBeAttached();
  await versions.getByRole("button", { name: "An earlier version" }).click();
  const list = versions
    .getByRole("list", { name: "Versions of the text" })
    .getByRole("listitem");
  await expect(list).toHaveCount(2);
  await expect(list.nth(0)).toContainText("Showing now");
  await expect(list.nth(0)).toContainText(/by Scripted( spare)? · scripted/);

  // Text that was changed but can't be read again says so, rather than showing the old text as if it were the new.
  await page.route("**/sections", (route) => route.abort());
  await list.nth(1).getByRole("button", { name: "Bring back" }).click();
  await expect(card(page).getByRole("alert")).toBeVisible();
  await page.unroute("**/sections");
  await list.nth(0).getByRole("button", { name: "Bring back" }).click();
  await expect(list.nth(0)).toContainText("Showing now");
  await expect(card(page).getByRole("alert")).toHaveCount(0);

  await list.nth(1).getByRole("button", { name: "Bring back" }).click();
  await expect(list.nth(1)).toContainText("Showing now");
  await expect(
    list.nth(0).getByRole("button", { name: "Bring back" }),
  ).toBeVisible();
  await expect(card(page)).toContainText(
    `${concept} is explained here by the scripted model`,
  );
});

test("the journey's menu shows what it has cost, and the Menu what they all have", async ({
  page,
}) => {
  const concept = `Tephra ${unique()}`;
  await page.goto("/");
  await page.getByLabel("What are you curious about?").fill(concept);
  await page.getByRole("button", { name: "Explore", exact: true }).click();
  await expect(card(page)).toContainText(
    `${concept} is explained here by the scripted model`,
  );

  await page.getByRole("button", { name: "Journey", exact: true }).click();
  await page.getByRole("button", { name: "Costs of this journey" }).click();
  const costs = page.getByRole("dialog", { name: `What ${concept} has cost` });
  await expect(costs.getByText("So far")).toBeVisible();
  await costs.getByRole("button", { name: "Close dialog" }).click();
  await expect(costs).toHaveCount(0);

  await page.getByRole("link", { name: "Lapillos: all journeys" }).click();
  await page.getByRole("button", { name: "Menu" }).click();
  await page.getByRole("link", { name: "Costs" }).click();
  await expect(page).toHaveURL("/costs");
  await expect(
    page.getByRole("heading", { name: "Every journey" }),
  ).toBeVisible();
  await expect(page.getByText("This month").first()).toBeVisible();
});
