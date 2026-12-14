import { expect, test, type Page } from "@playwright/test";

// A Chat beside the map about the open Concept. The scripted model gives every reply the same sentence.

const unique = () => `x${Date.now().toString(36)}`;
const card = (page: Page) => page.locator('article.card[aria-hidden="false"]');

async function startJourney(page: Page, concept: string) {
  await page.goto("/");
  await page.getByLabel("What are you curious about?").fill(concept);
  await page.getByRole("button", { name: "Explore", exact: true }).click();
  await expect(card(page).getByRole("status")).toHaveText("Reading");
}

test("a Chat beside the map replies, keeps what was said, and can be cleared", async ({
  page,
}) => {
  const name = `Lava ${unique()}`;
  await startJourney(page, name);

  await card(page).getByRole("button", { name: "Chat", exact: true }).click();
  const chat = page.getByRole("complementary", { name: `Chat about ${name}` });
  await expect(
    chat.getByText(
      "Only you see this chat. From the model, not checked against Sources.",
    ),
  ).toBeVisible();
  await expect(
    card(page).getByRole("button", { name: "Chat", exact: true }),
  ).toHaveAttribute("aria-pressed", "true");

  const box = chat.getByLabel(`Say something about ${name}`);
  await expect(box).toBeFocused();
  await box.fill("Why does it glow?");
  await box.press("Enter");
  const log = chat.getByRole("log");
  await expect(log.getByText("Why does it glow?")).toBeVisible();
  await expect(
    log.getByText(
      `The scripted model chats about ${name} with this reply, whatever was said.`,
    ),
  ).toBeVisible();
  await expect(box).toHaveValue("");

  // Nothing said joins the Concept's text.
  await expect(card(page).getByText("Why does it glow?")).toHaveCount(0);

  // Escape closes it and goes back to the text. The Chat is kept.
  await box.press("Escape");
  await expect(chat).toHaveCount(0);
  await expect(card(page).locator(".text")).toBeFocused();
  await page.reload();
  await expect(card(page).getByRole("status")).toHaveText("Reading");
  await card(page).getByRole("button", { name: "Chat", exact: true }).click();
  await expect(log.getByText("Why does it glow?")).toBeVisible();

  await chat.getByRole("button", { name: "Clear chat…" }).click();
  await chat.getByRole("button", { name: "Clear", exact: true }).click();
  await expect(log.getByText("Why does it glow?")).toHaveCount(0);
  await expect(log.getByText(/^Ask about/)).toBeVisible();
});

test("a journey shared to read can still be chatted about", async ({
  page,
}) => {
  await startJourney(page, `Basalt ${unique()}`);
  await page.route(/\/api\/journeys\/[0-9a-f-]{36}$/, async (route) => {
    if (route.request().method() !== "GET") return route.fallback();
    const response = await route.fetch();
    const view = await response.json();
    await route.fulfill({
      response,
      json: {
        ...view,
        owner: { id: "00000000-0000-0000-0000-0000000000ad", name: "Ada" },
        access: "read",
        sharing: "read",
      },
    });
  });
  await page.reload();
  await expect(card(page).getByRole("status")).toHaveText("Reading");

  await expect(
    card(page).getByRole("button", { name: "Tell me more" }),
  ).toHaveCount(0);
  await expect(
    card(page).getByRole("button", { name: "Chat", exact: true }),
  ).toBeVisible();
});
