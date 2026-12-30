import { expect, test, type Page } from "@playwright/test";
import { chooseInTopic } from "./card";
import type { BridgeEvent, JourneyView } from "../src/ai";

// Build a bridge: topics named apart from the map wait in a panel beside it until a Bridge joins them to it. The
// scripted model bridges through its volcano topics, with "leads to" on every hop, and finds no bridge to a name with
// "nowhere" in it. A name with "elusive" in it spends the first try's cap and is bridged by one more try; one with
// "unreachable" is bridged by neither.

const unique = () => `x${Date.now().toString(36)}`;
const card = (page: Page) => page.locator('article.card[aria-hidden="false"]');
const panel = (page: Page) =>
  page.getByRole("complementary", { name: /^Build a bridge/ });
const topics = (page: Page) =>
  panel(page).getByRole("tabpanel", { name: /^Topics/ });

async function startJourney(page: Page, concept: string, wikipedia = false) {
  await page.goto("/");
  if (wikipedia) {
    await page.locator(".source-picker summary").click();
    await page.getByLabel(/^Use Wikipedia/).check();
  }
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

test("an admin can try Hop checks and turn them off without changing saved evidence", async ({
  page,
}) => {
  async function choose(name: RegExp) {
    await page.goto("/settings");
    const option = page.getByRole("radio", { name });
    await option.check();
    const save = page.getByRole("button", { name: "Save changes" });
    if (await save.isEnabled()) {
      await save.click();
      await expect(page.getByText(/Settings saved/)).toBeVisible();
    }
  }
  try {
    await choose(/^Admins only/);
    await page.reload();
    await expect(
      page.getByRole("radio", { name: /^Admins only/ }),
    ).toBeChecked();
    await startJourney(page, `Magma ${unique()}`, true);
    await openPanel(page);
    await addLoose(page, `Jazz ${unique()}`);
    await topics(page).getByRole("button", { name: "Bridge it" }).click();
    const supported = page
      .getByRole("button", { name: /Supported by a Source/ })
      .first();
    await supported.click();
    const detail = page.locator(".hop-detail:popover-open");
    await expect(detail).toContainText("A scripted passage");
    await expect(detail.getByRole("link")).toContainText("Wikipedia");
    await page.keyboard.press("Escape");
    await page
      .getByRole("button", { name: /No supporting quote found/ })
      .first()
      .press("Enter");
    await expect(detail).toContainText("Passages checked");
    const journey = page.url();
    await choose(/^Disabled/);
    await page.goto(journey);
    await expect(supported).toBeVisible();
  } finally {
    await choose(/^Disabled/);
  }
});

test("a topic is bridged to the map, and goes back to Build a bridge when the Bridge is removed", async ({
  page,
}) => {
  await startJourney(page, `Magma ${unique()}`, true);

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
  await expect(page.locator(".hop-label").first()).toContainText("leads to");
  const linked = page
    .getByRole("button", { name: /Linked on Wikipedia/ })
    .first();
  await linked.click();
  await expect(page.locator(".hop-detail:popover-open")).toContainText(
    "may be about something else",
  );
  await page.keyboard.press("Escape");
  const unchecked = page
    .getByRole("button", { name: /From the model, not checked/ })
    .first();
  await unchecked.press("Enter");
  await expect(page.locator(".hop-detail:popover-open")).toContainText(
    "No direct link",
  );
  await page.keyboard.press("Escape");
  const bar = page.getByRole("region", { name: "Bridge", exact: true });
  await expect(bar).toContainText(`to ${name}`);

  // Try another replaces it in place.
  const before = await page.locator(".stone[data-bridge]").count();
  await bar.getByRole("button", { name: "Try another" }).click();
  await expect(end).toBeVisible();
  await expect(page.locator(".stone[data-bridge]")).toHaveCount(before);

  // Wait for the replacement Bridge to finish growing and focus its last stone.
  await expect(end.locator("button.topic")).toBeFocused();
  // Restore the map at the Bridge before deleting the bookmarked stone.
  await page.reload();
  await expect(end.locator("button.topic")).toBeFocused();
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
  await expect(page.locator("button.pebble")).toBeFocused();
  await expect(card(page)).toHaveCount(0);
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

test("exploring any stone of a Bridge cements it: its stones become ordinary topics, its bar only offering to write the rest", async ({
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
  // Simulate focus on an unrelated Cross-link. Dimming must never reveal a cemented Hop.
  const gone = page.locator(".hop-label[data-gone]").first();
  await gone.evaluate((label) => label.setAttribute("data-dimmed", ""));
  await expect(gone).toHaveCSS("opacity", "0");
  // It can't be swapped or removed now, but its other topics can still be written.
  const bar = page.getByRole("region", { name: "Bridge", exact: true });
  await expect(
    bar.getByRole("button", { name: "Write the bridge" }),
  ).toBeVisible();
  await expect(
    bar.getByRole("button", { name: /^(Try another|Remove bridge)$/ }),
  ).toHaveCount(0);
});

test("Write the bridge explores each of its topics in turn, and the bar goes once all are written", async ({
  page,
}) => {
  await startJourney(page, `Obsidian ${unique()}`);
  await openPanel(page);
  const name = `Glassblowing ${unique()}`;
  await addLoose(page, name);
  await topics(page).getByRole("button", { name: "Bridge it" }).click();
  const bar = page.getByRole("region", { name: "Bridge", exact: true });
  await expect(bar).toContainText(`to ${name}`);
  const count = await page.locator(".stone[data-bridge]").count();
  expect(count).toBeGreaterThan(1);

  await bar.getByRole("button", { name: "Write the bridge" }).click();

  // Every stone is written, the topic at its end too, and with nothing left to write the bar goes.
  await expect(bar).toHaveCount(0, { timeout: 15_000 });
  await expect(page.locator(".stone[data-bridge]")).toHaveCount(0);
  await page.locator(".stone", { hasText: name }).click();
  await expect(card(page).getByRole("status")).toHaveText("Reading");
  await expect(card(page).locator(".text:not([hidden])")).not.toBeEmpty();

  // After a reload too.
  await page.reload();
  await expect(card(page).getByRole("status")).toHaveText("Reading");
  await expect(
    page.getByRole("region", { name: "Bridge", exact: true }),
  ).toHaveCount(0);
});

test("a try that spends its cap asks once to think more, and one more try finds the bridge", async ({
  page,
}) => {
  await startJourney(page, `Pumice ${unique()}`);
  await openPanel(page);
  const name = `Elusive caldera ${unique()}`;
  await addLoose(page, name);

  // With no price set for the scripted model, the estimate is only the cap.
  await expect(
    topics(page).getByRole("button", { name: "Bridge it" }),
  ).toHaveAttribute("data-tip", /up to 10¢\.$/);
  await topics(page).getByRole("button", { name: "Bridge it" }).click();

  const more = topics(page).getByRole("group", {
    name: `One more try at ${name}`,
  });
  await expect(more).toContainText(
    "It needs more thinking to find this one. Let it spend up to 30¢ more?",
  );
  await expect(page.locator(".stone", { hasText: name })).toHaveCount(0);
  await more.getByRole("button", { name: "Let it" }).click();

  await expect(page.locator(".stone", { hasText: name })).toBeVisible();
  await expect(
    page.getByRole("region", { name: "Bridge", exact: true }),
  ).toContainText(`to ${name}`);
});

test("one more try that finds no bridge either says so, and No lets the first try go", async ({
  page,
}) => {
  await startJourney(page, `Tuff ${unique()}`);
  await openPanel(page);
  const name = `Unreachable crater ${unique()}`;
  await addLoose(page, name);
  await topics(page).getByRole("button", { name: "Bridge it" }).click();
  const more = topics(page).getByRole("group", {
    name: `One more try at ${name}`,
  });
  await more.getByRole("button", { name: "Let it" }).click();
  await expect(topics(page).getByRole("alert")).toContainText(
    "Even with more room to think",
  );
  await expect(more).toHaveCount(0);

  // Asked again, it reaches its cap again; No puts the topic back as it was.
  await topics(page).getByRole("button", { name: "Try again…" }).click();
  await topics(page).getByRole("button", { name: "Bridge it" }).click();
  await more.getByRole("button", { name: "No" }).click();
  await expect(more).toHaveCount(0);
  await expect(
    topics(page).getByRole("button", { name: "Bridge it" }),
  ).toBeVisible();
});

test("a Bridge another tab has cemented can't be removed: the bar says why, and keeps only Write the bridge", async ({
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

  // This tab asks every few seconds what has changed. Here it hears nothing until it tries to remove the Bridge.
  let removing = false;
  page.on("request", (request) => {
    removing ||= request.method() === "DELETE";
  });
  await page.route("**/api/journeys/*", (route) =>
    removing ? route.continue() : route.abort(),
  );

  // Meanwhile, another tab explores one of its stones.
  const other = await context.newPage();
  await other.goto(page.url());
  // The map resumes at the far end. Fit it before choosing the first stone.
  const firstStone = other.locator(".stone[data-bridge]").first();
  await expect(firstStone).toBeAttached();
  await other.keyboard.press("f");
  await firstStone.click();
  await expect(card(other).getByRole("status")).toHaveText("Reading");
  await other.close();

  await bar.getByRole("button", { name: "Remove bridge" }).click();
  await expect(bar).toContainText(
    "This bridge is part of the map now: delete one of its topics to take it away.",
  );
  await expect(bar.getByRole("button", { name: "Remove bridge" })).toHaveCount(
    0,
  );
  await expect(bar.getByRole("button", { name: "Try another" })).toHaveCount(0);
  await expect(
    bar.getByRole("button", { name: "Write the bridge" }),
  ).toBeVisible();
  await expect(page.locator(".stone[data-bridge]")).toHaveCount(0);
  await bar.getByRole("button", { name: /^Close/ }).click();
  await expect(bar).toHaveCount(0);
});

test("removal and replacement warn about other Bridges and replacement clears all deleted stones", async ({
  page,
}) => {
  const root = `Magma ${unique()}`;
  await startJourney(page, root);
  await openPanel(page);
  await addLoose(page, `Music ${unique()}`);
  let replacement: BridgeEvent;
  // Simulate a descendant added by an agent and a stone on another Bridge ending there.
  await page.route("**/api/journeys/*", async (route) => {
    const response = await route.fetch();
    const view = (await response.json()) as JourneyView;
    const bridge = view.bridges?.[0];
    if (bridge) {
      const stones = view.concepts.filter((c) => c.bridgeId === bridge.id);
      replacement = {
        type: "bridged",
        bridgeId: "new",
        replaced: bridge.id,
        concepts: [
          { ...stones[0], id: "90003", name: "Replacement", bridgeId: "new" },
        ],
        deleted: [...stones.map((stone) => stone.id), "90001", "90002"],
      };
      bridge.removesConcepts = replacement.deleted.length;
      bridge.removesBridges = 1;
      view.concepts.push(
        {
          ...stones[0],
          id: "90001",
          name: "Extra descendant",
          status: "Reading",
          opened: true,
          parentId: stones[0].id,
          bridgeId: null,
        },
        { ...stones[0], id: "90002", name: "Distant stone", bridgeId: "other" },
      );
    }
    await route.fulfill({ response, json: view });
  });
  await topics(page).getByRole("button", { name: "Bridge it" }).click();
  const bar = page.getByRole("region", { name: "Bridge", exact: true });
  await expect(bar).toBeVisible();
  await page.unroute("**/api/journeys/*");
  const extra = page
    .locator(".stone")
    .filter({ hasText: /Extra descendant|Distant stone/ });
  await expect(extra).toHaveCount(2);
  const total = (await page.locator(".stone[data-bridge]").count()) + 1;
  for (const name of ["Remove bridge", "Reach further", "Try another"]) {
    await bar.getByRole("button", { name }).click();
    await expect(bar).toContainText(
      `${total} stones in total and 1 other bridge`,
    );
    if (name !== "Try another")
      await bar.getByRole("button", { name: "Keep it" }).click();
  }
  const planned = Promise.withResolvers<void>();
  await page.route("**/loose-topics/*/bridge", async (route) => {
    await planned.promise;
    await route.fulfill({
      body: `${JSON.stringify(replacement)}\n{"type":"done"}\n`,
    });
  });
  await page.route("**/concepts/90001/sections", (route) =>
    route.fulfill({ json: [] }),
  );
  await bar.getByRole("button", { name: "Try another" }).click();
  await page.locator(".stone", { hasText: "Extra descendant" }).click();
  await expect(card(page).getByRole("heading", { level: 1 })).toHaveText(
    "Extra descendant",
  );
  planned.resolve();
  await expect(
    page.locator(".stone", { hasText: "Replacement" }),
  ).toBeVisible();
  await expect(extra).toHaveCount(0);
  await page.getByRole("button", { name: `Back to ${root}` }).click();
  await expect(card(page).getByRole("heading", { level: 1 })).toHaveText(root);
});

test("Another way to… bridges two explored topics, its last Hop drawn even with Cross-links hidden, and deleting where it ends warns that it goes too", async ({
  page,
}) => {
  const root = `Magma ${unique()}`;
  await startJourney(page, root);
  const heading = card(page).getByRole("heading", { level: 1 });
  const explored = (name: string) =>
    page.locator('.stone[data-status="Reading"]', {
      has: page.locator(".name").getByText(name, { exact: true }),
    });

  // Explore one of its topics, then go back to where the journey started.
  const first = (await page
    .locator(".face.topic")
    .first()
    .locator(".name")
    .textContent())!;
  await page.locator(".face.topic").first().click();
  await expect(heading).toHaveText(first);
  await expect(card(page).getByRole("status")).toHaveText("Reading");
  await page.getByRole("button", { name: `Back to ${root}` }).click();
  await expect(heading).toHaveText(root);

  // Another way to… opens Build a bridge on Between two, from the topic it was chosen on.
  await chooseInTopic(card(page), "Another way to…");
  const between = panel(page).getByRole("tabpanel", { name: "Between two" });
  await expect(
    panel(page).getByRole("tab", { name: "Between two" }),
  ).toHaveAttribute("aria-selected", "true");
  await expect(
    between.getByRole("combobox", { name: /^From/ }).locator("option:checked"),
  ).toHaveText(root);
  await between
    .getByRole("combobox", { name: /^To/ })
    .selectOption({ label: first });
  const steer = between.getByRole("textbox", {
    name: /The way you’d like it to go/,
  });
  await steer.fill("elusive");
  await between.getByRole("button", { name: "Bridge them" }).click();
  const offer = between.getByRole("button", { name: "Let it" });
  await expect(offer).toBeVisible();
  await panel(page)
    .getByRole("button", { name: "Close Build a bridge" })
    .click();
  await chooseInTopic(card(page), "Another way to…");
  await expect(offer).toBeVisible();
  await expect(steer).toHaveValue("elusive");
  await between.getByRole("button", { name: "No", exact: true }).click();
  await steer.fill("by way of glass");
  // Another tab and back keeps what was picked.
  await panel(page).getByRole("tab", { name: "New topic" }).click();
  await panel(page).getByRole("tab", { name: "Between two" }).click();
  await expect(
    between.getByRole("combobox", { name: /^To/ }).locator("option:checked"),
  ).toHaveText(first);
  await expect(
    between.getByRole("textbox", { name: /The way you’d like it to go/ }),
  ).toHaveValue("by way of glass");
  await between.getByRole("button", { name: "Bridge them" }).click();

  // The Bridge grows from the first, and its last Hop reaches the second, labelled, even with Cross-links hidden.
  const bar = page.getByRole("region", { name: "Bridge", exact: true });
  await expect(bar).toContainText(`Another way from ${root} to ${first}`);
  await expect(bar).toContainText("by way of glass");
  await expect(panel(page)).toHaveCount(0);
  await expect(page.locator(".closing-hop")).toHaveCount(1);
  await page.getByRole("checkbox", { name: /^Cross-links/ }).uncheck();
  await expect(page.locator(".closing-hop")).toHaveCount(1);

  // Try another replaces it between the same two: its stones go, and new ones take their place.
  const bridgeStones = page.locator(
    ".react-flow__node:has(.stone[data-bridge])",
  );
  const before = await bridgeStones.count();
  const old = await bridgeStones.first().getAttribute("data-id");
  await bar.getByRole("button", { name: "Try another" }).click();
  await expect(page.locator(`.react-flow__node[data-id="${old}"]`)).toHaveCount(
    0,
  );
  await expect(bar).toContainText(`Another way from ${root} to ${first}`);
  await expect(bridgeStones).toHaveCount(before);
  await expect(page.locator(".closing-hop")).toHaveCount(1);
  await bar.getByRole("button", { name: "Close the bridge's bar" }).click();

  // Deleting the topic it ends on says the Bridge goes too, and it does.
  await explored(first).click();
  await expect(heading).toHaveText(first);
  // Escape dismisses the Hop explanation and leaves the reading card in place.
  const detail = page.locator(".hop-detail:popover-open");
  await page.locator(".hop-mark").last().press("Enter");
  await expect(detail).toBeVisible();
  await page.keyboard.press("Escape");
  await expect(detail).toHaveCount(0);
  await expect(heading).toHaveText(first);
  await chooseInTopic(card(page), "Delete…");
  const asked = page.getByRole("dialog", {
    name: `Delete “${first}” for good?`,
  });
  await expect(asked).toContainText(
    "A bridge not yet explored that ends on it goes too.",
  );
  await asked.getByRole("button", { name: "Delete", exact: true }).click();
  await expect(page.locator(".stone[data-bridge]")).toHaveCount(0);
  await expect(page.locator(".closing-hop")).toHaveCount(0);
});
