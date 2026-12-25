import { expect, test, type Page } from "@playwright/test";

// The server has two scripted providers (Scripted:Spare in playwright.config.ts): "Scripted", which the setting
// names, and "Scripted spare". A Concept whose name says "out of quota" fails with Scripted as an account out of
// credit would, and Scripted spare writes it. Checking a scripted provider again always passes.

const unique = () => `x${Date.now().toString(36)}`;

const card = (page: Page) => page.locator('article.card[aria-hidden="false"]');

/** Makes Scripted the one that writes again, as the choice is the server's and lasts between tests. */
async function writeWithScripted(page: Page) {
  // One left out of credit must be checked again first, and the server allows that once in 10 seconds.
  await expect(async () => {
    const { models } = await (await page.request.get("/api/models")).json();
    if (
      models.some(
        (m: { provider: string; state: string }) =>
          m.provider === "Scripted" && m.state !== "Ready",
      )
    ) {
      await page.request.post("/api/models/Scripted/test");
    }
    const switched = await page.request.put("/api/models/current", {
      data: { provider: "Scripted" },
    });
    expect(switched.ok()).toBe(true);
  }).toPass({ intervals: [1000, 2000], timeout: 15_000 });
}

test.beforeEach(async ({ page }) => writeWithScripted(page));
test.afterEach(async ({ page }) => writeWithScripted(page));

test("the start page names the model that writes, and the reader can switch to another", async ({
  page,
}) => {
  await page.goto("/");
  await expect(
    page.locator(".start small", { hasText: "Written by AI" }),
  ).toContainText("Written by AI with Scripted");

  await page.getByRole("link", { name: "Change model" }).click();
  await expect(page).toHaveURL("/models");
  const main = page.getByRole("main");
  const providers = main
    .getByRole("list", { name: "Providers" })
    .getByRole("listitem");
  await expect(providers).toHaveCount(2);
  await expect(providers.nth(0)).toContainText("Writing now · Ready");
  await providers.nth(1).getByRole("button", { name: "Use this one" }).click();

  await expect(main.getByRole("status")).toContainText(
    "Scripted spare writes from now on",
  );
  await expect(providers.nth(1)).toContainText("Writing now");
  await page.goBack();
  await expect(
    page.locator(".start small", { hasText: "Written by AI" }),
  ).toContainText("Written by AI with Scripted spare");
});

test("a provider out of credit says so, and switching lets the Concept be written", async ({
  page,
}) => {
  const concept = `Lava ${unique()} out of quota`;
  await page.goto("/");
  await page.getByLabel("What are you curious about?").fill(concept);
  await page.getByRole("button", { name: "Explore", exact: true }).click();

  // The dialog opens by itself, naming the provider that ran out.
  const dialog = page.getByRole("dialog", {
    name: "Scripted is out of credit",
  });
  await expect(dialog).toBeVisible();
  await expect(dialog).toContainText("Nothing was written.");
  const spare = dialog
    .getByRole("listitem")
    .filter({ hasText: "scripted spare" });
  const out = dialog.getByRole("listitem").filter({ hasText: "Out of credit" });
  await expect(out).toContainText(
    "Scripted says this account is out of credit or quota.",
  );
  await expect(out.getByRole("button", { name: "Use this one" })).toHaveCount(
    0,
  );

  await spare.getByRole("button", { name: "Use this one" }).click();
  await expect(
    page.getByRole("dialog", { name: "AI models" }).getByRole("status"),
  ).toContainText("Scripted spare writes");
  await page.getByRole("button", { name: "Write it now" }).click();

  await expect(page.getByRole("dialog")).toHaveCount(0);
  await expect(card(page).getByRole("status")).toHaveText("Reading");
  await expect(card(page)).toContainText(
    `${concept} is explained here by the scripted model`,
  );
});

test("the card offers another model after running out, and the map can open the list too", async ({
  page,
}) => {
  const concept = `Ash ${unique()} out of quota`;
  await page.goto("/");
  await page.getByLabel("What are you curious about?").fill(concept);
  await page.getByRole("button", { name: "Explore", exact: true }).click();
  await page
    .getByRole("dialog", { name: "Scripted is out of credit" })
    .getByRole("button", { name: "Close" })
    .click();

  const failure = card(page).getByRole("alert");
  await expect(failure).toContainText("This couldn't be written.");
  await failure.getByRole("button", { name: "Choose another model" }).click();
  await expect(page.getByRole("dialog", { name: "AI models" })).toBeVisible();
  await page.getByRole("button", { name: "Close dialog" }).click();

  await page.locator(".masthead").getByRole("button", { name: "Menu" }).click();
  await page
    .locator(".masthead")
    .getByRole("link", { name: "AI models" })
    .click();
  await expect(page).toHaveURL("/models");
  await expect(page).toHaveTitle("AI models · Lapillos");
  // The way back to the journey, past another page looked at since.
  await page
    .getByRole("navigation", { name: "Pages" })
    .getByRole("link", { name: "Costs" })
    .click();
  await expect(page.getByRole("heading", { level: 1 })).toHaveText("Costs");
  await page.getByRole("button", { name: `Back to ${concept}` }).click();
  await expect(card(page)).toBeVisible();
});

test("every page has the mark, which leads to all journeys, and a Menu with AI models", async ({
  page,
}) => {
  const home = page.getByRole("link", { name: "Lapillos: all journeys" });
  const menu = page.locator(".masthead").getByRole("button", { name: "Menu" });

  await page.goto("/");
  await menu.click();
  await page
    .locator(".masthead")
    .getByRole("link", { name: "AI models" })
    .click();
  await expect(page.getByRole("heading", { level: 1 })).toHaveText("AI models");

  await home.click();
  await expect(page).toHaveURL("/journeys");
  await menu.click();
  await page
    .locator(".masthead")
    .getByRole("link", { name: "New journey" })
    .click();
  await expect(page).toHaveURL("/");
});
