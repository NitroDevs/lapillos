import { expect, test, type Page } from "@playwright/test";
import { serverUrl } from "./ports";

// Text from the model, Wikipedia, Zotero or another reader's journey may try to slip a link or an image into the page.
// These tests bring such text in through an imported journey, and check that the page shows it as plain words and
// loads nothing it shouldn't. The scripted model and Wikipedia write the journey first (see playwright.config.ts).

const unique = () => `x${Date.now().toString(36)}`;
const card = (page: Page) => page.locator('article.card[aria-hidden="false"]');

/** Starts a journey that uses Wikipedia, and waits for its first Concept to be written. */
async function startJourney(page: Page, concept: string) {
  await page.goto("/");
  await page.getByLabel("What are you curious about?").fill(concept);
  await page.locator(".source-picker summary").click();
  await page.getByLabel(/^Use Wikipedia/).check();
  await page.getByRole("button", { name: "Explore", exact: true }).click();
  await expect(card(page).getByRole("status")).toHaveText("Reading");
  await expect(card(page)).toContainText(
    `${concept} is explained here by the scripted model`,
  );
}

const HOSTILE = [
  "Read [the full guide](https://evil.example/login) before going on.",
  'Or open <a href="https://evil.example/raw">this page</a>, or https://evil.example/bare, or www.evil.example.',
  '![tracker](https://evil.example/t.png) <img src="https://evil.example/i.png" alt="pixel">',
  "This sentence cites the first passage.[1] This one cites a number the journey never had.[7]",
].join("\n\n");

test("links and images in shared text show as plain words, and only real citations open", async ({
  page,
}) => {
  const root = `Tephra ${unique()}`;
  await page.route("https://upload.wikimedia.org/**", (route) =>
    route.fulfill({
      contentType: "image/svg+xml",
      body: '<svg xmlns="http://www.w3.org/2000/svg" width="96" height="64"/>',
    }),
  );
  await startJourney(page, root);
  const journeyId = /\/journeys\/([\w-]+)/.exec(page.url())![1];

  const exported = await page.request.get(`/api/journeys/${journeyId}/export`);
  const file = await exported.json();
  file.concepts[0].sections[0].text = HOSTILE;

  await page.goto("/journeys");
  await page.getByLabel("Import journey").setInputFiles({
    name: "shared.json",
    mimeType: "application/json",
    buffer: Buffer.from(JSON.stringify(file)),
  });
  await expect(page).not.toHaveURL(`/journeys/${journeyId}`);
  await expect(card(page)).toContainText(
    "Read the full guide before going on.",
  );

  const text = card(page).locator("section").first();
  await expect(text).toContainText("this page");
  await expect(text).toContainText("https://evil.example/bare");
  await expect(text.locator("a")).toHaveCount(0);
  await expect(text.locator("p img")).toHaveCount(0);
  await expect(
    card(page).locator('[href*="evil.example"], [src*="evil.example"]'),
  ).toHaveCount(0);
  // The passage the server holds opens. The made-up number is only a number.
  await expect(
    card(page).getByRole("button", { name: "Wikipedia passage 1" }),
  ).toBeVisible();
  await expect(card(page).locator('button[data-citation="7"]')).toHaveCount(0);
});

// Vite's dev server serves the pages in the other tests. Here the server serves the built web app itself, as once
// deployed, so that its content security policy is in force. Build the web app first to run this one.
test.describe("the built web app", () => {
  const app = serverUrl;

  test.beforeEach(async ({ request }) => {
    const page = await request.get(`${app}/`);
    test.skip(
      !(page.headers()["content-type"] ?? "").startsWith("text/html"),
      "The web app is not built.",
    );
    expect(page.headers()["content-security-policy"]).toContain(
      "default-src 'none'",
    );
  });

  test("works within its content security policy, which stops anything else", async ({
    page,
  }) => {
    await page.addInitScript(() => {
      (window as any).violations = [];
      document.addEventListener("securitypolicyviolation", (e) =>
        (window as any).violations.push(
          `${e.effectiveDirective} ${e.blockedURI}`,
        ),
      );
    });
    await page.route("https://upload.wikimedia.org/**", (route) =>
      route.fulfill({
        contentType: "image/svg+xml",
        body: '<svg xmlns="http://www.w3.org/2000/svg" width="96" height="64"/>',
      }),
    );
    await page.goto(app);
    await expect(page.getByLabel("What are you curious about?")).toBeVisible();

    const root = `Tephra ${unique()}`;
    await page.getByLabel("What are you curious about?").fill(root);
    await page.locator(".source-picker summary").click();
    await page.getByLabel(/^Use Wikipedia/).check();
    await page.getByRole("button", { name: "Explore", exact: true }).click();
    await expect(card(page)).toContainText(
      `${root} is explained here by the scripted model`,
    );
    await expect(
      card(page).getByRole("img", {
        name: `The main image of Wikipedia's article ${root}`,
      }),
    ).toBeVisible();
    await card(page)
      .getByRole("button", { name: "Wikipedia passage 1" })
      .click();
    await expect(
      card(page).getByRole("complementary", { name: "Wikipedia passage 1" }),
    ).toBeVisible();
    await page.getByRole("button", { name: /^Obsidian/ }).click();
    await expect(card(page)).toContainText(
      "Obsidian is explained here by the scripted model",
    );
    await page.getByRole("link", { name: "Lapillos: all journeys" }).click();
    await expect(
      page.getByRole("link", { name: new RegExp(`^${root}`) }),
    ).toBeVisible();

    expect(await page.evaluate(() => (window as any).violations)).toEqual([]);

    // Proof that the policy is in force: a request to another site is stopped.
    await page.evaluate(() =>
      fetch("https://evil.example/").catch(() => undefined),
    );
    await expect
      .poll(() => page.evaluate(() => (window as any).violations.length))
      .toBe(1);
    expect(await page.evaluate(() => (window as any).violations[0])).toMatch(
      /^connect-src https:\/\/evil\.example/,
    );
  });
});
