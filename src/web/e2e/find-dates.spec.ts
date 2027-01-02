import {
  expect,
  test,
  type APIRequestContext,
  type Page,
} from "@playwright/test";
import { callTool } from "./callTool";

// Find dates with the in-app model (docs/adr/0049), which the scripted model answers: an Event for each topic.

/** The tests share a server, where what is left would be in the way of the next. */
const tokens: string[] = [];
test.afterEach(async ({ request }) => {
  const { asks } = await (await request.get("/api/me/asks")).json();
  for (const ask of asks)
    if (ask.state === "waiting" || ask.state === "taken")
      await request.delete(`/api/me/asks/${ask.id}`);
  for (const id of tokens.splice(0))
    await request.delete(`/api/me/agent-tokens/${id}`);
});

const part = (text: string) => ({ text, model: "test", passages: [] });

/** A journey with a start and these topics, all with text, as an agent writes them: nothing is dated. */
async function journeyOf(request: APIRequestContext, topics: string[]) {
  const { token, id } = await (
    await request.post("/api/me/agent-tokens", {
      data: { name: "Calendar", access: "write", days: 1 },
    })
  ).json();
  tokens.push(id);
  const tool = (name: string, args: Record<string, unknown>) =>
    callTool(request, token, name, args);
  const name = `Glass ${Date.now().toString(36)}`;
  const { id: journeyId, rootId } = await tool("start_journey", { name });
  const write = (conceptId: string, text: string) =>
    tool("add_section", { journeyId, conceptId, section: part(text) });
  await write(rootId, "Glass is old.");
  const add = async (topic: string): Promise<string> => {
    const { conceptId } = await tool("add_concept", {
      journeyId,
      parentId: rootId,
      name: topic,
      why: "",
    });
    await write(conceptId, `${topic} has a history.`);
    return conceptId;
  };
  const ids: string[] = [];
  for (const topic of topics) ids.push(await add(topic));
  return { name, journeyId, rootId, ids, tool, add, write };
}

/** As on a server that doesn't let agents be asked. */
const withoutAgents = (page: Page) =>
  page.route("**/api/me", async (route) => {
    const response = await route.fetch();
    const me = await response.json();
    await route.fulfill({
      response,
      json: { ...me, mcp: { ...me.mcp, asks: false } },
    });
  });

/** The scripted model has no price. */
const withPrice = (page: Page) =>
  page.route(/\/dates(\/next)?$/, async (route) => {
    if (route.request().method() === "DELETE") return route.continue();
    const headers = {
      ...route.request().headers(),
      "sec-fetch-site": "same-origin",
    };
    const response = await route.fetch({ headers });
    if (!response.ok()) return route.fulfill({ response });
    const view = {
      ...(await response.json()),
      price: { input: 2, output: 10 },
    };
    await route.fulfill({ response, json: view });
  });

const toolbar = (page: Page) => page.getByRole("navigation", { name: "Map" });
const find = (page: Page) =>
  toolbar(page).getByRole("button", { name: /^Find dates/ });
const panelOf = (page: Page) => page.getByRole("region", { name: "Dates" });
const press = (page: Page, name: string) =>
  panelOf(page).getByRole("button", { name, exact: true }).click();
/** Counts the steps, each of which may call the model. */
const stepsOf = (page: Page) => {
  const steps: string[] = [];
  page.on("request", (r) => {
    if (r.url().endsWith("/dates/next")) steps.push(r.url());
  });
  return steps;
};
const wide = { width: 1700, height: 900 };

test("the owner finds dates with no agent, sees the cost first, and reads only what is new later", async ({
  page,
  request,
}, info) => {
  const { journeyId, rootId, add, write } = await journeyOf(request, [
    "Early use",
    "Later use",
    "Kilns",
    "Lenses",
    "Undated use",
  ]);
  await withoutAgents(page);
  await withPrice(page);
  await page.setViewportSize(wide);
  const steps = stepsOf(page);
  await page.goto(`/journeys/${journeyId}`);
  await expect(find(page)).toHaveText("Find dates (6 new)");
  await find(page).click();
  const panel = panelOf(page);
  await expect(panel).toBeFocused();
  await expect(panel).toContainText(
    "6 topics to read, then the Eras, about $0.02.",
  );
  await info.attach("cost", {
    body: await page.screenshot(),
    contentType: "image/png",
  });
  await press(page, "Cancel");
  await expect(panel).toHaveCount(0);
  await expect(find(page)).toBeFocused();
  expect(steps).toEqual([]);

  await find(page).click();
  await press(page, "Find dates");
  await expect(panel).toContainText("5 Events and 2 Eras are on the Timeline.");
  expect(steps).toHaveLength(2);
  await page.getByRole("button", { name: "Timeline", exact: true }).click();
  await expect(page.locator(".timeline-list")).toContainText("Kilns begins");
  await info.attach("timeline", {
    body: await page.screenshot(),
    contentType: "image/png",
  });
  await page.getByRole("button", { name: "Map", exact: true }).click();
  await press(page, "Close");

  // Nothing new: nothing is asked.
  await expect(find(page)).toHaveText("Find dates");
  await find(page).click();
  await expect(panel).toContainText("Dates are up to date.");
  await press(page, "Close");
  expect(steps).toHaveLength(2);

  // A Section more, and a topic more.
  await write(rootId, "### Trade\n\nIt went far.");
  await find(page).click();
  await expect(panel).toContainText("1 topic with new text, then the Eras,");
  await press(page, "Cancel");
  await add("Mirrors");
  await find(page).click();
  await expect(panel).toContainText("2 topics to read, then the Eras,");
  await press(page, "Find dates");
  await expect(panel).toContainText("7 Events and 2 Eras are on the Timeline.");
});

test("finding dates is paused, goes on at once, and from the start page after seeing the cost", async ({
  page,
  request,
}) => {
  const topics = Array.from({ length: 9 }, (_, i) => `Use ${i + 1}`);
  const { name, journeyId, add } = await journeyOf(request, topics);
  await page.setViewportSize(wide);
  const hold = Promise.withResolvers<void>();
  let held = 0;
  await page.route("**/dates/next", async (route) => {
    if (held++ === 0) await hold.promise;
    await route.continue();
  });
  await page.goto(`/journeys/${journeyId}`);
  const panel = panelOf(page);
  await find(page).click();
  await press(page, "Find dates");
  await expect(panel).toContainText("Finding dates… 0 of 10 topics.");
  await expect.poll(() => held).toBe(1);
  await expect(find(page)).toBeDisabled();
  await press(page, "Pause");
  await expect(panel).toContainText("Pausing after this step.");
  hold.resolve();
  await expect(panel).toContainText("Paused after 8 of 10 topics.");
  expect(held).toBe(1);

  // More to read than was agreed, so the cost is shown again.
  await add("Use 10");
  await press(page, "Go on");
  await expect(panel).toContainText("3 topics to read");
  await press(page, "Cancel");

  // Left, it is offered on the start page, which has no plan to show for it.
  await page.goto("/");
  await expect(
    page.getByRole("button", { name: `Resume planned journey: ${name}` }),
  ).toHaveCount(0);
  await page
    .getByRole("button", { name: `Go on finding dates: ${name}` })
    .click();
  await expect(panel).toContainText(
    "Paused after 8 of 11 topics. 3 topics to read",
  );
  await press(page, "Go on");
  await expect(panel).toContainText(
    "11 Events and 2 Eras are on the Timeline.",
  );
  await page.goto("/");
  await expect(page.getByText("What are you curious about?")).toBeVisible();
  await expect(
    page.getByRole("button", { name: `Go on finding dates: ${name}` }),
  ).toHaveCount(0);
});

test("paused with nothing more to read, it goes on at once, and can be given up", async ({
  page,
  request,
}) => {
  const topics = Array.from({ length: 17 }, (_, i) => `Use ${i + 1}`);
  const { name, journeyId } = await journeyOf(request, topics);
  await page.setViewportSize(wide);
  let hold = Promise.withResolvers<void>();
  await page.route("**/dates/next", async (route) => {
    await hold.promise;
    await route.continue();
  });
  await page.goto(`/journeys/${journeyId}`);
  const panel = panelOf(page);
  /** Starts, and pauses during the first step: before it, there is none to wait for. */
  const pauseAfter = async (button: string, after: string) => {
    const step = page.waitForRequest("**/dates/next");
    await press(page, button);
    await step;
    await press(page, "Pause");
    await expect(panel).toContainText("Pausing after this step.");
    hold.resolve();
    await expect(panel).toContainText(`Paused after ${after} topics.`);
    hold = Promise.withResolvers<void>();
  };
  await find(page).click();
  await pauseAfter("Find dates", "8 of 18");
  await pauseAfter("Go on", "16 of 18");
  await press(page, "Stop here");
  await expect(panel).toHaveCount(0);
  await expect(find(page)).toBeFocused();
  await expect(find(page)).toHaveText("Find dates (2 new)");
  await page.goto("/");
  await expect(page.getByText("What are you curious about?")).toBeVisible();
  await expect(
    page.getByRole("button", { name: `Go on finding dates: ${name}` }),
  ).toHaveCount(0);
});

test("My agent decides who finds dates, and the in-app model waits for an agent that was asked", async ({
  page,
  request,
}) => {
  const { journeyId } = await journeyOf(request, ["Kilns"]);
  await page.setViewportSize(wide);
  const steps = stepsOf(page);
  await page.goto(`/journeys/${journeyId}`);
  const choice = page.getByRole("checkbox", { name: "My agent" });
  const asks = page.getByRole("region", { name: "Your agent" });
  await expect(choice).not.toBeChecked();
  await find(page).click();
  await expect(panelOf(page)).toContainText("2 topics to read");
  await expect(asks).toHaveCount(0);

  await choice.check();
  await find(page).click();
  await expect(asks).toContainText("Find dates Waiting for your agent…");
  await expect(panelOf(page)).toHaveCount(0);
  await expect(find(page)).toBeDisabled();
  await asks.getByRole("button", { name: "Cancel Find dates" }).click();
  await expect(asks).toContainText("Cancelled.");

  // Asked elsewhere, as by another Person, which this page hasn't heard of.
  await choice.uncheck();
  await page.route("**/api/me/asks", (route) => route.abort());
  await request.post(`/api/journeys/${journeyId}/askDates`, { data: {} });
  await find(page).click();
  await expect(panelOf(page)).toContainText("An agent has been asked to find");
  await expect(
    panelOf(page).getByRole("button", { name: "Find dates", exact: true }),
  ).toHaveCount(0);
  expect(steps).toEqual([]);
});

test("the Eras an agent made are revised only when the reader ticks the box", async ({
  page,
  request,
}) => {
  const { journeyId, rootId, ids, tool } = await journeyOf(request, [
    "Kilns",
    "Lenses",
    "Mirrors",
    "Windows",
    "Bottles",
  ]);
  await tool("set_timeline", {
    journeyId,
    model: "test",
    concepts: [
      { conceptId: rootId, events: [{ name: "First glass", date: "1400" }] },
      { conceptId: ids[0], events: [{ name: "First kiln", date: "1900" }] },
    ],
    eras: [{ name: "All of it", date: "1400/1900" }],
  });
  await page.setViewportSize(wide);
  await page.goto(`/journeys/${journeyId}`);
  const panel = panelOf(page);
  const box = panel.getByRole("checkbox", {
    name: /Also revise the 1 Era your agent made/,
  });
  await find(page).click();
  await expect(box).not.toBeChecked();
  await expect(panel).toContainText("4 topics to read, at a cost");
  await press(page, "Find dates");
  await expect(panel).toContainText("6 Events and 1 Era are on the Timeline.");
  await press(page, "Close");

  // Only the Eras are left, and only if the reader says so.
  await expect(find(page)).toHaveText("Find dates");
  await find(page).click();
  await expect(panel).toContainText("No topic has anything new to read.");
  const start = panel.getByRole("button", { name: "Find dates", exact: true });
  await expect(start).toBeDisabled();
  await box.check();
  await expect(panel).toContainText("The Eras to revise");
  await start.click();
  await expect(panel).toContainText("6 Events and 2 Eras are on the Timeline.");
});

test("a topic that couldn’t be read is named, and tried again with the next press", async ({
  page,
  request,
}) => {
  const { journeyId } = await journeyOf(request, ["Unreadable use"]);
  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto(`/journeys/${journeyId}`);
  await page.getByRole("button", { name: "Map", exact: true }).click();
  const options = page.getByRole("button", { name: /^Map options/ });
  await options.click();
  await page.getByRole("button", { name: /^Find dates/ }).click();
  const panel = panelOf(page);
  await press(page, "Find dates");
  await expect(panel).toContainText(
    "2 topics couldn’t be read for dates, as the call to the model failed",
  );
  await expect(panel).toContainText("Find dates tries again.");
  await press(page, "Close");
  await expect(options).toBeFocused();
  await options.click();
  await page.getByRole("button", { name: "Find dates (2 new)" }).click();
  await press(page, "Find dates");
  await expect(panel).toContainText(
    "1 topic couldn’t be read for dates, as the call to the model failed: Unreadable use.",
  );
});

test("while a plan is being written, it goes on first or what is written is dated", async ({
  page,
}) => {
  await page.setViewportSize(wide);
  await page.goto("/");
  await page.getByLabel("What are you curious about?").fill("Glass");
  await page.getByRole("button", { name: /Plan a journey/ }).click();
  await page
    .getByLabel("What do you want this journey to help you understand?")
    .fill("Follow the history of glass");
  await page.getByRole("button", { name: "Preview plan" }).click();
  await page
    .getByRole("checkbox", { name: /Find dates for the Timeline/ })
    .uncheck();
  // The first Concept is written, and the reader pauses there.
  const hold = Promise.withResolvers<void>();
  await page.route("**/plan/next", async (route) => {
    await hold.promise;
    await route.continue();
  });
  await page.getByRole("button", { name: "Create and write journey" }).click();
  await page.getByRole("button", { name: "Pause", exact: true }).click();
  hold.resolve();
  await page.getByRole("button", { name: "Open journey" }).click();

  const panel = panelOf(page);
  await find(page).click();
  await expect(panel).toContainText(
    "This journey’s plan is still being written.",
  );
  await expect(panel).toContainText("Written so far: 1 topic to read");
  await press(page, "Date what is written");
  await expect(panel).toContainText("1 Event is on the Timeline.");
  await find(page).click();
  await expect(panel).toContainText("Nothing new is written yet.");
  await press(page, "Go on with the plan");
  await expect(
    page.getByRole("heading", { name: "Journey written", exact: true }),
  ).toBeVisible({ timeout: 30000 });
  await expect(page.getByText(/Events.* on the Timeline\./)).toBeVisible();
  await page.getByRole("button", { name: "Open journey" }).click();
  await expect(find(page)).toHaveText("Find dates");

  // The plan has ended, and its threshold still holds. The scripted model has no price, so it can’t be checked.
  const id = /journeys\/([^/?]+)/.exec(page.url())![1];
  await page.request.put(`/api/journeys/${id}/plan`, {
    data: { detailed: false, stopAt: 1 },
  });
  const added = page.waitForResponse(/moreTopics/);
  await page.getByRole("button", { name: "More topics" }).click();
  await added;
  await page.getByRole("button", { name: "Whole map", exact: true }).click();
  await page.locator(".face.topic").first().click();
  await expect(page.locator(".card")).toContainText("scripted model");
  await expect(find(page)).toHaveText("Find dates (1 new)");
  await find(page).click();
  await press(page, "Find dates");
  await expect(panel).toContainText("spending threshold can’t be checked");
  await panel.getByLabel("Pause at USD").fill("");
  await press(page, "Go on");
  await expect(panel).toContainText("on the Timeline.");
});

test("someone who can edit but isn’t the owner needs their agent for it", async ({
  page,
  request,
}) => {
  const { journeyId } = await journeyOf(request, ["Kilns"]);
  await page.route(`**/api/journeys/${journeyId}`, async (route) => {
    const response = await route.fetch();
    if (!response.ok()) return route.fulfill({ response });
    await route.fulfill({
      response,
      json: { ...(await response.json()), access: "edit", sharing: "edit" },
    });
  });
  await page.setViewportSize(wide);
  await page.goto(`/journeys/${journeyId}`);
  await expect(find(page)).toHaveText("Find dates (tick My agent)");
  await expect(find(page)).toBeDisabled();
  await page.getByRole("checkbox", { name: "My agent" }).check();
  await expect(find(page)).toHaveText("Find dates (2 new)");
  await expect(find(page)).toBeEnabled();
  await withoutAgents(page);
  await page.reload();
  await expect(toolbar(page).getByText("Cross-links")).toBeVisible();
  await expect(page.getByRole("checkbox", { name: "My agent" })).toHaveCount(0);
  await expect(find(page)).toHaveCount(0);
});
