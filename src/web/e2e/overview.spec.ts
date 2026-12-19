import { expect, test, type Page } from "@playwright/test";

// A journey's overview, from the Menu inside it and from its row in the Library.

const unique = () => `x${Date.now().toString(36)}`;
const card = (page: Page) => page.locator('article.card[aria-hidden="false"]');

test("a journey's overview shows how it began, its shape, and facts, from the Menu and the Library", async ({
  page,
}) => {
  const name = `Maar ${unique()}`;
  await page.goto("/");
  await page.getByLabel("What are you curious about?").fill(name);
  const wikipedia = page.getByRole("checkbox", { name: /Use Wikipedia/ });
  if (!(await wikipedia.isChecked())) await wikipedia.check();
  await page.getByRole("button", { name: "Explore", exact: true }).click();
  await expect(card(page).getByRole("status")).toHaveText("Reading");

  await page.locator(".masthead").getByRole("button", { name: "Menu" }).click();
  await page.getByRole("button", { name: "Overview", exact: true }).click();
  const overview = page.getByRole("dialog", { name });
  await expect(overview).toContainText("Started here on");
  await expect(overview.locator(".overview-setup")).toContainText("Wikipedia");
  await expect(overview.getByRole("img", { name: /^Its shape/ })).toBeVisible();
  await expect(overview).toContainText("What it was written from");
  await expect(overview).toContainText(/of its \d+ topics are explored/);
  // The owner sees the cost; the scripted model has no price set.
  await expect(overview).toContainText("What it has cost");
  await overview.getByRole("button", { name: "Close dialog" }).click();
  await expect(overview).toHaveCount(0);

  await page.goto("/journeys");
  await page.getByRole("button", { name: `Overview of ${name}` }).click();
  await expect(page.getByRole("dialog", { name })).toContainText(
    "Started here on",
  );
});
