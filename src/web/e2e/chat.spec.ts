import { expect, test, type Page } from "@playwright/test";
import { turnTo } from "./card";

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

  // Both menus stand clear of it, beside one another.
  const at = (menu: string) =>
    page
      .getByRole("button", { name: menu, exact: true })
      .evaluate((e) => e.getBoundingClientRect().toJSON());
  const [journeyMenu, menu] = [await at("Journey"), await at("Menu")];
  const left = await chat.evaluate((e) => e.getBoundingClientRect().left);
  expect(menu.right).toBeLessThanOrEqual(left);
  expect(menu.left - journeyMenu.right).toBeLessThan(40);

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

  // It is saved only once the reply has ended, which is when it can be cleared.
  await expect(chat.getByRole("button", { name: "Clear chat…" })).toBeVisible();

  // Escape closes it and goes back to the text. The Chat is kept.
  await box.press("Escape");
  await expect(chat).toHaveCount(0);
  await expect(card(page).locator(".text:not([hidden])")).toBeFocused();
  await page.reload();
  await expect(card(page).getByRole("status")).toHaveText("Reading");
  await card(page).getByRole("button", { name: "Chat", exact: true }).click();
  await expect(log.getByText("Why does it glow?")).toBeVisible();

  await chat.getByRole("button", { name: "Clear chat…" }).click();
  await chat.getByRole("button", { name: "Clear", exact: true }).click();
  await expect(log.getByText("Why does it glow?")).toHaveCount(0);
  await expect(log.getByText(/^Ask about/)).toBeVisible();
});

test("a Chat can draw on Sources, and words in a reply go on the map", async ({
  page,
}) => {
  const name = `Obsidian ${unique()}`;
  await page.goto("/");
  await page.getByLabel("What are you curious about?").fill(name);
  await page.locator(".source-picker summary").click();
  const wikipedia = page.getByRole("checkbox", { name: /Use Wikipedia/ });
  if (!(await wikipedia.isChecked())) await wikipedia.check();
  await page.getByRole("button", { name: "Explore", exact: true }).click();
  await expect(card(page).getByRole("status")).toHaveText("Reading");

  await card(page).getByRole("button", { name: "Chat", exact: true }).click();
  const chat = page.getByRole("complementary", { name: `Chat about ${name}` });
  await chat.getByRole("checkbox", { name: /Draw on Sources/ }).check();
  await expect(
    chat.getByText(/Replies read the journey’s Sources first/),
  ).toBeVisible();
  const box = chat.getByLabel(`Say something about ${name}`);
  await box.fill("Where is it found?");
  await box.press("Enter");
  const log = chat.getByRole("log");
  await expect(log.getByText("Drawn from 1 passage")).toBeVisible();
  // The number nobody issued is taken out.
  await expect(log.locator("sup[data-cite]")).toHaveText(["1"]);

  // Words selected in the reply become a topic.
  await log.getByText(/^The scripted model chats about/).evaluate((p) => {
    const text = p.firstChild!;
    const at = text.textContent!.indexOf("scripted model");
    const range = document.createRange();
    range.setStart(text, at);
    range.setEnd(text, at + "scripted model".length);
    getSelection()!.removeAllRanges();
    getSelection()!.addRange(range);
    p.dispatchEvent(new MouseEvent("mouseup", { bubbles: true }));
  });
  await chat.getByRole("button", { name: "Explore “scripted model”" }).click();
  await expect(chat.getByRole("status")).toContainText(
    `Added scripted model under ${name}.`,
  );
  await expect(
    page.locator(".react-flow__node", { hasText: "You found it in your Chat" }),
  ).toBeVisible();

  // The switch stays on for this Chat.
  await page.reload();
  await expect(card(page).getByRole("status")).toHaveText("Reading");
  await card(page).getByRole("button", { name: "Chat", exact: true }).click();
  await expect(
    chat.getByRole("checkbox", { name: /Draw on Sources/ }),
  ).toBeChecked();
});

test("a Diagram asked for in a Chat is saved to the topic, and nothing else is", async ({
  page,
}) => {
  const name = `Magma ${unique()}`;
  await startJourney(page, name);
  await card(page).getByRole("button", { name: "Chat", exact: true }).click();
  const chat = page.getByRole("complementary", { name: `Chat about ${name}` });
  const box = chat.getByLabel(`Say something about ${name}`);
  await box.fill("Draw a diagram of it");
  await box.press("Enter");
  const drawings = chat.getByRole("button", { name: "Expand diagram" });
  await expect(drawings).toHaveCount(1);

  // Going on with it leaves the first one as it was.
  await box.fill("Make it a timeline");
  await box.press("Enter");
  await expect(drawings).toHaveCount(2);
  await expect(chat.getByRole("button", { name: "Save as Asset" })).toHaveCount(
    2,
  );
  const saving = page.waitForResponse((r) => r.url().endsWith("/chat/diagram"));
  await chat.getByRole("button", { name: "Save as Asset" }).last().click();
  expect((await saving).status()).toBe(201);
  await expect(chat.getByText(`Saved to ${name}.`)).toBeVisible();
  await page.screenshot({ path: test.info().outputPath("chat-diagram.png") });

  // The Chat stays open until the reader goes to see it among the topic's Assets.
  await chat.getByRole("button", { name: "Open it" }).click();
  const assets = page.locator(".journey-assets");
  await expect(assets).toContainText(`Timeline from ${name}`);
  await expect(assets).toContainText(`From a Chat about ${name}`);
  await expect(
    assets.getByRole("heading", { name: `Timeline from ${name}` }),
  ).toBeFocused();
  await expect(assets).not.toContainText("Version");
  await assets.screenshot({ path: test.info().outputPath("asset.png") });
  // Deleted there, it can be saved again from the Chat, as a new one.
  await expect(card(page).getByRole("tab", { name: /^Assets/ })).toHaveText(
    "Assets1",
  );
  await assets.getByRole("button", { name: "Delete…" }).click();
  await assets.getByRole("button", { name: "Delete Diagram" }).click();
  await expect(assets.getByText(`Timeline from ${name}`)).toHaveCount(0);
  await expect(card(page).getByRole("tab", { name: /^Assets/ })).toHaveText(
    "Assets",
  );
  await turnTo(card(page), "Read");
  await expect(chat).toBeVisible();
  const again = page.waitForResponse((r) => r.url().endsWith("/chat/diagram"));
  await chat.getByRole("button", { name: "Save as Asset" }).last().click();
  expect((await again).status()).toBe(201);
  // Nothing of it joins the text.
  await expect(card(page).getByText(/The scripted model draws/)).toHaveCount(0);
  await expect(
    card(page).getByRole("button", { name: "Expand diagram" }),
  ).toHaveCount(0);

  // On a phone the Chat covers the map, and its Diagrams still fit.
  await page.setViewportSize({ width: 375, height: 760 });
  await drawings.first().scrollIntoViewIfNeeded();
  expect(
    await chat.evaluate((e) => e.scrollWidth - e.clientWidth),
  ).toBeLessThanOrEqual(0);
  await page.screenshot({ path: test.info().outputPath("phone.png") });
});

test("a page pasted in a Chat is read, added to the topic, and read again for a Question", async ({
  page,
}) => {
  const name = `Munsey ${unique()}`;
  await startJourney(page, name);
  await card(page).getByRole("button", { name: "Chat", exact: true }).click();
  const chat = page.getByRole("complementary", { name: `Chat about ${name}` });
  const box = chat.getByLabel(`Say something about ${name}`);
  await box.fill("What does https://example.com/news/Detective say?");
  await box.press("Enter");
  await expect(chat.getByText(/^Drawn from/)).toBeVisible();
  await chat.getByRole("button", { name: "Add to topic" }).click();
  await expect(chat.getByText(`Added to ${name}`)).toBeVisible();

  await turnTo(card(page), "Sources");
  const added = card(page).getByRole("region", { name: "Pages added" });
  await expect(
    added.getByRole("link", { name: "Detective | Scripted site" }),
  ).toHaveAttribute("href", "https://example.com/news/Detective");
  await added.scrollIntoViewIfNeeded();
  await page.screenshot({ path: test.info().outputPath("page-added.png") });

  // The journey uses no Sources, and the Question still draws on the page.
  await turnTo(card(page), "Read");
  await card(page).getByPlaceholder("Ask a question").fill("Who was he?");
  await card(page).getByPlaceholder("Ask a question").press("Enter");
  // The answer is in the text, which the card turns to.
  await expect(card(page).getByRole("tab", { name: "Read" })).toHaveAttribute(
    "aria-selected",
    "true",
  );
  await turnTo(card(page), "Sources");
  await expect(
    card(page)
      .getByRole("region", { name: "Sources" })
      .getByRole("link", { name: /Detective/ }),
  ).toBeVisible();

  await added.getByRole("button", { name: /^Remove/ }).click();
  await expect(added).toHaveCount(0);
  await expect(
    chat.getByRole("button", { name: "Add to topic" }),
  ).toBeVisible();

  // A long link breaks across lines instead of widening the Chat, on a laptop and a phone.
  await box.fill(
    `Here is one: https://example.com/2022/12/27/${"detective".repeat(12)}-retires-after-51-years`,
  );
  await box.press("Enter");
  await expect(chat.getByRole("button", { name: "Add to topic" })).toHaveCount(
    2,
  );
  // Nor does one in a block of code, which the scripted model never writes.
  await chat
    .locator(".said.model")
    .last()
    .evaluate((reply) => {
      const code = document.createElement("pre");
      code.textContent = `GET https://example.com/${"detective".repeat(12)}`;
      const table = document.createElement("table");
      const link = document.createElement("a");
      link.textContent = `https://example.com/${"detective".repeat(12)}`;
      table.insertRow().insertCell().append(link);
      reply.prepend(code, table);
    });
  for (const [width, height] of [
    [1280, 720],
    [375, 760],
  ]) {
    await page.setViewportSize({ width, height });
    await chat
      .getByRole("button", { name: "Add to topic" })
      .last()
      .scrollIntoViewIfNeeded();
    expect(
      await chat
        .getByRole("log")
        .evaluate((log) => log.scrollWidth - log.clientWidth),
    ).toBe(0);
    await page.screenshot({
      path: test.info().outputPath(`long-link-${width}.png`),
    });
  }
});

test("words in a reply start a journey of their own, linked both ways", async ({
  page,
}) => {
  const name = `Pumice ${unique()}`;
  await startJourney(page, name);
  await card(page).getByRole("button", { name: "Chat", exact: true }).click();
  const chat = page.getByRole("complementary", { name: `Chat about ${name}` });
  const box = chat.getByLabel(`Say something about ${name}`);
  await box.fill("Where does it float?");
  await box.press("Enter");
  // Words can be picked once the reply is whole, when the chat can be cleared.
  await expect(chat.getByRole("button", { name: "Clear chat…" })).toBeVisible();
  const log = chat.getByRole("log");
  await log.getByText(/^The scripted model chats about/).evaluate((p) => {
    const text = p.firstChild!;
    const at = text.textContent!.indexOf("scripted model");
    const range = document.createRange();
    range.setStart(text, at);
    range.setEnd(text, at + "scripted model".length);
    getSelection()!.removeAllRanges();
    getSelection()!.addRange(range);
    p.dispatchEvent(new MouseEvent("mouseup", { bubbles: true }));
  });

  await chat.getByRole("button", { name: "Start a journey from this" }).click();
  await expect(chat.getByRole("status")).toContainText(
    "Started a journey: Scripted model.",
  );
  // The card it was started from lists it, without loading the journey again.
  const startedHere = card(page).locator(".journey-links");
  await expect(startedHere).toContainText("Journeys started here");

  await startedHere.getByRole("button", { name: "Scripted model" }).click();
  await expect(card(page).getByRole("heading", { level: 1 })).toHaveText(
    "Scripted model",
  );
  await expect(card(page).getByRole("status")).toHaveText("Reading");
  const back = card(page).locator(".journey-links");
  await expect(back).toContainText(`Started from ${name}`);
  await back.getByRole("button", { name }).click();
  await expect(card(page).getByRole("heading", { level: 1 })).toHaveText(name);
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

test("words in a reply are kept for a bridge, then bridged to from Build a bridge", async ({
  page,
}) => {
  const name = `Tuff ${unique()}`;
  await startJourney(page, name);
  await card(page).getByRole("button", { name: "Chat", exact: true }).click();
  const chat = page.getByRole("complementary", { name: `Chat about ${name}` });
  const box = chat.getByLabel(`Say something about ${name}`);
  await box.fill("What is it made of?");
  await box.press("Enter");
  await expect(chat.getByRole("button", { name: "Clear chat…" })).toBeVisible();
  await chat
    .getByRole("log")
    .getByText(/^The scripted model chats about/)
    .evaluate((p) => {
      const text = p.firstChild!;
      const at = text.textContent!.indexOf("scripted model");
      const range = document.createRange();
      range.setStart(text, at);
      range.setEnd(text, at + "scripted model".length);
      getSelection()!.removeAllRanges();
      getSelection()!.addRange(range);
      p.dispatchEvent(new MouseEvent("mouseup", { bubbles: true }));
    });

  await chat.getByRole("button", { name: "Keep for a bridge" }).click();
  await expect(chat.getByRole("status")).toContainText(
    "Kept scripted model in Build a bridge.",
  );
  await page.getByRole("button", { name: /^Map options/ }).click();
  await expect(
    page.getByRole("button", { name: /^Build a bridge/ }),
  ).toContainText("1");

  // Bridge it now swaps the Chat for Build a bridge, with the topic's choices open.
  await chat.getByRole("button", { name: "Bridge it now" }).click();
  await expect(chat).toHaveCount(0);
  const panel = page.getByRole("complementary", { name: /^Build a bridge/ });
  await panel.getByRole("button", { name: "Bridge it" }).click();
  await expect(
    page
      .locator(".stone")
      .filter({ has: page.getByText("scripted model", { exact: true }) }),
  ).toBeVisible();
});
