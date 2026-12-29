import { expect, test, type Page } from "@playwright/test";

// The Chat about a whole journey, beside the map. The scripted model names the Start in every reply, and suggests two
// topics, one of them waiting on the map, when a message has the word "suggest".

const unique = () => `x${Date.now().toString(36)}`;
const card = (page: Page) => page.locator('article.card[aria-hidden="false"]');
const whole = (page: Page) =>
  page.getByRole("complementary", { name: "Chat about the whole journey" });

async function startJourney(page: Page, concept: string) {
  await page.goto("/");
  await page.getByLabel("What are you curious about?").fill(concept);
  await page.getByRole("button", { name: "Explore", exact: true }).click();
  await expect(card(page).getByRole("status")).toHaveText("Reading");
}

/** The toolbar's button, which a small screen has behind another. */
const toolbarChat = (page: Page) =>
  page.getByRole("button", { name: "Chat about the whole journey" });

test("the panel switches between the topic's Chat and the whole journey's, by keyboard too", async ({
  page,
}) => {
  // Leave room for the full toolbar alongside the 400px Chat panel.
  await page.setViewportSize({ width: 1680, height: 800 });
  const name = `Lava ${unique()}`;
  await startJourney(page, name);

  await toolbarChat(page).click();
  const chat = whole(page);
  await expect(chat.getByText(/^Ask what this journey covers/)).toBeVisible();
  await expect(toolbarChat(page)).toHaveAttribute("aria-pressed", "true");
  const box = chat.getByLabel("Say something about the whole journey");
  await expect(box).toBeFocused();
  await box.fill("How does it hang together?");
  await box.press("Enter");
  await expect(
    chat.getByText(/^The scripted model chats about the whole journey, from/),
  ).toBeVisible();

  const about = chat.getByRole("group", { name: "What to chat about" });
  await expect(
    about.getByRole("button", { name: "Whole journey" }),
  ).toHaveAttribute("aria-pressed", "true");
  await about.getByRole("button", { name: "This topic" }).focus();
  await page.keyboard.press("Enter");

  // The topic's own Chat is another, and says which it is. The focus stays on the switch.
  const topic = page.getByRole("complementary", { name: `Chat about ${name}` });
  await expect(topic.getByLabel(`Say something about ${name}`)).toBeVisible();
  await expect(topic.getByRole("button", { name: "This topic" })).toBeFocused();
  await expect(topic.getByText("How does it hang together?")).toHaveCount(0);
  await expect(toolbarChat(page)).toHaveAttribute("aria-pressed", "false");
  await expect(
    card(page).getByRole("button", { name: "Chat", exact: true }),
  ).toHaveAttribute("aria-pressed", "true");

  // The toolbar goes back to the journey's, which was kept, and closes it.
  await toolbarChat(page).click();
  await expect(chat.getByText("How does it hang together?")).toBeVisible();
  await toolbarChat(page).click();
  await expect(chat).toHaveCount(0);
});

test("a reply leads to topics on the map, and what it suggests joins with a click", async ({
  page,
}) => {
  const name = `Lava ${unique()}`;
  await startJourney(page, name);
  await toolbarChat(page).click();
  const chat = whole(page);
  const box = chat.getByLabel("Say something about the whole journey");
  await box.fill("What would you suggest?");
  await box.press("Enter");

  const suggested = chat.getByRole("list", { name: "Suggested topics" });
  await expect(suggested.getByRole("listitem")).toHaveCount(2);
  // The form it came in is taken out of the reply.
  await expect(chat.getByRole("log")).not.toContainText("<suggest>");

  // One waits on the map already: it is shown there, unexplored, and the Chat stays open.
  await suggested.getByRole("button", { name: "Show it: Obsidian" }).click();
  const waiting = page.locator("[data-stone]", { hasText: "Obsidian" });
  await expect(waiting).toBeFocused();
  await expect(card(page)).toHaveCount(0);
  await expect(chat).toBeVisible();

  // The other isn't, and nothing is added until the reader says so.
  await expect(
    page.locator(".react-flow__node", { hasText: "Magma chamber" }),
  ).toHaveCount(0);
  await suggested
    .getByRole("button", { name: "Add to map: Magma chamber" })
    .click();
  await expect(
    suggested.getByRole("button", { name: "Show it: Magma chamber" }),
  ).toBeVisible();

  // The Start's name in the reply opens it.
  await chat
    .locator(".said")
    .getByRole("button", { name, exact: true })
    .click();
  await expect(card(page).getByRole("heading", { name })).toBeVisible();
  await expect(chat).toBeVisible();
  await expect(
    page.locator(".react-flow__node", { hasText: "Magma chamber" }),
  ).toBeVisible();

  // It is still on the map, and known to be, when the page is opened again.
  await page.reload();
  await expect(card(page).getByRole("status")).toHaveText("Reading");
  await toolbarChat(page).click();
  await expect(
    suggested.getByRole("button", { name: "Show it: Magma chamber" }),
  ).toBeVisible();
});

test("a reply begun before switching Chats shows when it is kept, and clearing one leaves the other", async ({
  page,
}) => {
  const name = `Lava ${unique()}`;
  await startJourney(page, name);
  await toolbarChat(page).click();
  const chat = whole(page);
  const box = chat.getByLabel("Say something about the whole journey");
  await box.fill("Go on");
  await box.press("Enter");
  const reply = chat.getByText(/^The scripted model chats about the whole/);
  await expect(chat.getByRole("button", { name: "Clear chat…" })).toBeVisible();

  // The scripted model is too quick to switch away from, so the server says once that it is still writing.
  let told = false;
  await page.route(/\/api\/journeys\/[^/]+\/chat$/, async (route) => {
    if (route.request().method() !== "GET" || told) return route.fallback();
    told = true;
    await route.fulfill({
      json: { drawOnSources: false, messages: [], replying: true },
    });
  });
  const topic = page.getByRole("complementary", { name: `Chat about ${name}` });
  await chat.getByRole("button", { name: "This topic" }).click();
  await topic.getByRole("button", { name: "Whole journey" }).click();
  await expect(chat.getByText("A reply is still being written…")).toBeVisible();
  await expect(box).not.toBeEditable();
  await expect(reply).toBeVisible();
  await expect(box).toBeEditable();

  // The topic's Chat is cleared after the reader has gone back to the journey's.
  await chat.getByRole("button", { name: "This topic" }).click();
  const topicBox = topic.getByLabel(`Say something about ${name}`);
  await topicBox.fill("Hello");
  await topicBox.press("Enter");
  let clear = () => {};
  const held = new Promise<void>((resolve) => (clear = resolve));
  await page.route(/\/concepts\/[^/]+\/chat$/, async (route) => {
    if (route.request().method() === "DELETE") await held;
    await route.fallback();
  });
  await topic.getByRole("button", { name: "Clear chat…" }).click();
  await topic.getByRole("button", { name: "Clear", exact: true }).click();
  await topic.getByRole("button", { name: "Whole journey" }).click();
  await expect(reply).toBeVisible();
  const cleared = page.waitForResponse(
    (r) => r.request().method() === "DELETE",
  );
  clear();
  await cleared;
  await expect(chat.getByRole("button", { name: "Clear chat…" })).toBeVisible();
  await expect(reply).toBeVisible();
});

test("on a phone, following a topic's name closes the Chat that covers the map", async ({
  page,
}) => {
  await page.setViewportSize({ width: 375, height: 760 });
  const name = `Lava ${unique()}`;
  await startJourney(page, name);
  await card(page).getByRole("button", { name: "Chat", exact: true }).click();
  await page
    .getByRole("group", { name: "What to chat about" })
    .getByRole("button", { name: "Whole journey" })
    .click();
  const chat = whole(page);
  const box = chat.getByLabel("Say something about the whole journey");
  await box.fill("What would you suggest?");
  await box.press("Enter");
  await chat.getByRole("button", { name: "Show it: Obsidian" }).click();
  await expect(chat).toHaveCount(0);
  await expect(
    page.locator("[data-stone]", { hasText: "Obsidian" }),
  ).toBeInViewport();
});

test("the toolbar folds beside Chat and can still close it", async ({
  page,
}) => {
  await page.setViewportSize({ width: 1280, height: 800 });
  await startJourney(page, `Lava ${unique()}`);
  await toolbarChat(page).click();
  await expect(
    whole(page).getByLabel("Say something about the whole journey"),
  ).toBeFocused();
  await page.getByRole("button", { name: /^Map options/ }).click();
  await expect(toolbarChat(page)).toHaveAttribute("aria-pressed", "true");
  await toolbarChat(page).click();
  await expect(whole(page)).toHaveCount(0);
  await expect(toolbarChat(page)).toHaveAttribute("aria-pressed", "false");
});
