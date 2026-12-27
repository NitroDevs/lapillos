import {
  expect,
  test,
  type APIRequestContext,
  type Page,
} from "@playwright/test";
import { webUrl } from "./ports";

// Lapillos as an MCP server: agent tokens are made in You, shown once, and work against /mcp.

const unique = () => `x${Date.now().toString(36)}`;

async function openYou(page: Page) {
  await page.goto("/");
  await page.locator(".masthead").getByRole("button", { name: "Menu" }).click();
  await page.getByRole("link", { name: "You", exact: true }).click();
  await expect(page).toHaveURL("/you");
  return page.getByRole("main");
}

test("an agent token is made in You, shown once with the command to connect, works on /mcp, and is revoked", async ({
  page,
  request,
}) => {
  const you = await openYou(page);
  const name = `Claude Code ${unique()}`;
  await you.getByRole("button", { name: "Make a token" }).click();
  const form = you.getByRole("form", { name: "Make an agent token" });
  await form.getByRole("textbox", { name: /^Name/ }).fill(name);
  await form.getByRole("radio", { name: "Read and write" }).check();
  await form.getByRole("button", { name: "Make the token" }).click();

  const token = await you
    .getByRole("textbox", { name: "The token" })
    .inputValue();
  expect(token).toMatch(/^lapillos_/);
  await expect(you.getByLabel("The command")).toContainText(
    `claude mcp add --transport http lapillos ${webUrl}/mcp --header "Authorization: Bearer ${token}"`,
  );
  const row = you.getByRole("listitem").filter({ hasText: name });
  await expect(row).toContainText("Reads and writes");
  await expect(row).toContainText("not used yet");

  // Once copied, it is gone for good.
  await you.getByRole("button", { name: "I’ve copied it" }).click();
  await expect(you.getByRole("textbox", { name: "The token" })).toHaveCount(0);

  // An agent signs in with it at /mcp, through the web app's own address.
  const listed = await request.post("/mcp", {
    headers: {
      Authorization: `Bearer ${token}`,
      Accept: "application/json, text/event-stream",
    },
    data: { jsonrpc: "2.0", id: 1, method: "tools/list", params: {} },
  });
  expect(listed.status()).toBe(200);
  expect(await listed.text()).toContain("list_journeys");

  await row.getByRole("button", { name: "Revoke…" }).click();
  await row.getByRole("button", { name: "Keep" }).click();
  await expect(row.getByRole("button", { name: "Revoke…" })).toBeFocused();
  await row.getByRole("button", { name: "Revoke…" }).click();
  await row
    .getByRole("group", { name: `Revoke ${name}` })
    .getByRole("button", { name: "Revoke" })
    .click();
  await expect(you.getByRole("listitem").filter({ hasText: name })).toHaveCount(
    0,
  );
  const refused = await request.post("/mcp", {
    headers: {
      Authorization: `Bearer ${token}`,
      Accept: "application/json, text/event-stream",
    },
    data: { jsonrpc: "2.0", id: 1, method: "tools/list", params: {} },
  });
  expect(refused.status()).toBe(401);
});

/** Calls one of the MCP server's tools with an agent token, answering the text of its result as JSON. */
async function callTool(
  request: APIRequestContext,
  token: string,
  name: string,
  args: Record<string, unknown>,
) {
  const response = await request.post("/mcp", {
    headers: {
      Authorization: `Bearer ${token}`,
      Accept: "application/json, text/event-stream",
    },
    data: {
      jsonrpc: "2.0",
      id: 1,
      method: "tools/call",
      params: { name, arguments: args },
    },
  });
  expect(response.status()).toBe(200);
  const body = await response.text();
  // A streamed answer comes as one event.
  const json = /^data: (.*)$/m.exec(body)?.[1] ?? body;
  const said = JSON.parse(json) as {
    result: { content: { text: string }[] };
  };
  return JSON.parse(said.result.content[0].text);
}

test("what an agent writes is marked as its own, and the owner marks it personal or public", async ({
  page,
  request,
}) => {
  const made = await request.post("/api/me/agent-tokens", {
    data: {
      name: "Claude Code",
      access: "write",
      days: 1,
      includesPersonal: true,
    },
  });
  const { token, id: tokenId } = (await made.json()) as {
    token: string;
    id: string;
  };
  const name = `Tide pools ${unique()}`;
  const journey = await callTool(request, token, "start_journey", {
    name,
    sources: ["wikipedia"],
  });
  const part = (text: string, visibility: string) => ({
    text: `${text} [1].`,
    model: "claude-opus-5-5",
    visibility,
    passages: [
      {
        number: 1,
        source: "wikipedia",
        title: "Tide pool",
        text: "A tide pool is a rocky pool on a seashore.",
        visibility,
      },
    ],
  });
  for (const [text, visibility] of [
    ["The sea fills them twice a day", "public"],
    ["Our beach has three", "personal"],
  ])
    await callTool(request, token, "add_section", {
      journeyId: journey.id,
      conceptId: journey.rootId,
      section: part(text, visibility),
    });
  await callTool(request, token, "add_concept", {
    journeyId: journey.id,
    parentId: journey.rootId,
    name: "Sea anemone",
    why: "What lives in the pools",
  });

  await page.goto(`/journeys/${journey.id}`);
  const card = page.locator(".card");
  // The Sections of its text, each with its mark, and not the list of Sources.
  const parts = card
    .locator(".text section")
    .filter({ has: page.locator(".section-marks") });
  await expect(parts).toHaveCount(2);
  await expect(parts.nth(0)).toContainText("Written by Claude Code");
  await expect(parts.nth(0).locator(".personal-mark")).toHaveCount(0);
  await expect(parts.nth(1).locator(".personal-mark")).toHaveText("Personal");
  await expect(card).toContainText("by Claude Code (claude-opus-5-5)");

  // The owner makes the personal part public.
  await parts.nth(1).getByRole("button", { name: "Make public" }).click();
  await expect(parts.nth(1).locator(".personal-mark")).toHaveCount(0);
  await expect(
    parts.nth(1).getByRole("button", { name: "Make personal" }),
  ).toBeVisible();

  // And keeps one Passage of the other part personal, from its note.
  await parts
    .nth(0)
    .getByRole("button", { name: "Wikipedia passage 1" })
    .click();
  const note = page.getByRole("complementary", { name: "Wikipedia passage 1" });
  await note.getByRole("button", { name: "Make personal" }).click();
  await expect(note).toContainText("Personal: a public link shows its title");
  await expect(note.getByRole("button", { name: "Make public" })).toBeVisible();

  await request.delete(`/api/me/agent-tokens/${tokenId}`);
});

test("an open journey shows what an agent adds without a reload, and exports for a repository", async ({
  page,
  request,
}) => {
  const made = await request.post("/api/me/agent-tokens", {
    data: { name: "Claude Code", access: "write", days: 1 },
  });
  const { token, id: tokenId } = (await made.json()) as {
    token: string;
    id: string;
  };
  const journey = await callTool(request, token, "start_journey", {
    name: `Rock pools ${unique()}`,
    sources: ["wikipedia"],
  });
  const part = (text: string) => ({
    text,
    model: "claude-opus-5-5",
    visibility: "public",
  });
  await callTool(request, token, "add_section", {
    journeyId: journey.id,
    conceptId: journey.rootId,
    section: part("Rock pools hold sea water at low tide."),
  });

  await page.goto(`/journeys/${journey.id}`);
  const card = page.locator(".card");
  await expect(card).toContainText("Rock pools hold sea water");

  // The agent writes while the page is open.
  await callTool(request, token, "add_section", {
    journeyId: journey.id,
    conceptId: journey.rootId,
    section: part("Limpets cling to their rocks."),
  });
  await callTool(request, token, "add_concept", {
    journeyId: journey.id,
    parentId: journey.rootId,
    name: "Limpet",
    why: "What clings to the rocks",
  });
  await expect(card).toContainText("Limpets cling", { timeout: 20_000 });
  await expect(page.getByText("Limpet", { exact: true })).toBeVisible({
    timeout: 20_000,
  });

  await page
    .locator(".masthead")
    .getByRole("button", { name: "Journey", exact: true })
    .click();
  const download = page.waitForEvent("download");
  await page
    .locator(".masthead")
    .getByRole("link", { name: "Export for a repository" })
    .click();
  expect((await download).url()).toContain(
    `/api/journeys/${journey.id}/export?for=repository`,
  );

  await request.delete(`/api/me/agent-tokens/${tokenId}`);
});

test("an import the server refuses says its first problem and how many more there are", async ({
  page,
  request,
}) => {
  const made = await request.post("/api/me/agent-tokens", {
    data: { name: "Claude Code", access: "write", days: 1 },
  });
  const { token, id: tokenId } = (await made.json()) as {
    token: string;
    id: string;
  };
  const journey = await callTool(request, token, "start_journey", {
    name: `Shingle ${unique()}`,
    sources: ["wikipedia"],
  });
  const file = await (
    await request.get(`/api/journeys/${journey.id}/export`)
  ).json();
  file.visits = ["nowhere", "elsewhere", "nothing"].map((conceptId) => ({
    at: "2026-01-01T00:00:00Z",
    conceptId,
  }));

  await page.goto("/journeys");
  await page.getByLabel("Import journey").setInputFiles({
    name: "broken.json",
    mimeType: "application/json",
    buffer: Buffer.from(JSON.stringify(file)),
  });
  await expect(page.getByRole("alert")).toContainText(
    "The file has 2 more problems too.",
  );

  await request.delete(`/api/me/agent-tokens/${tokenId}`);
});

test("an MCP Diagram survives restore and export, expands on mobile and leaves unsupported fences readable", async ({
  page,
  request,
}) => {
  const made = await request.post("/api/me/agent-tokens", {
    data: {
      name: "Diagram writer",
      access: "write",
      days: 1,
      includesPersonal: true,
    },
  });
  const { token, id } = await made.json();
  const journey = await callTool(request, token, "start_journey", {
    name: `Diagram ${unique()}`,
    sources: ["wikipedia"],
  });
  const text = [
    "The client calls the server [1].",
    "```mermaid",
    "flowchart LR",
    "Client[React client] --> Server[Journey API]",
    "```",
    "",
    "Later prose about lahars.",
    "",
    // CommonMark allows a space before the info string and a longer closing fence.
    "~~~~ mermaid",
    "",
    "  sequenceDiagram",
    "Reader->>App: Explore the café",
    "~~~~~",
    "```js",
    "const port = 5180;",
    "```",
    "```mermaid",
    "flowchart LR",
    "A --> B",
    'click A "https://example.invalid"',
    "```",
    "```mermaid",
    "timeline",
    "235 : An unfinished timeline",
  ].join("\n");
  await callTool(request, token, "add_section", {
    journeyId: journey.id,
    conceptId: journey.rootId,
    section: {
      text,
      model: "agent",
      visibility: "public",
      passages: [
        {
          number: 1,
          source: "wikipedia",
          title: "Client",
          text: "A client sends a request.",
          visibility: "public",
        },
      ],
    },
  });
  await request.delete(`/api/me/agent-tokens/${id}`);
  const base = `/api/journeys/${journey.id}`;
  await page.goto(`/journeys/${journey.id}`);
  const expands = page.getByRole("button", { name: "Expand diagram" });
  await expect(expands).toHaveCount(2);
  const expand = expands.first();
  await expect(page.locator("code.language-js")).toContainText("5180");
  await expect(page.locator("pre:visible")).toHaveCount(3);
  await expect(page.locator(".text sup").first()).toBeVisible();
  // A blank or indented first line still names the diagram, and its source describes both views.
  await expect(
    page.getByRole("img", { name: "Sequence diagram" }).first(),
  ).toHaveAccessibleDescription(/Reader->>App: Explore the café/);
  await expect(
    page.getByRole("img", { name: "Flowchart" }).last(),
  ).toHaveAccessibleDescription(/Client\[React client\]/);
  await expand.focus();
  await page.keyboard.press("Enter");
  const viewer = page.getByRole("dialog", { name: "Flowchart" });
  await expect(viewer).toBeVisible();
  await page.keyboard.press("Escape");
  await expect(viewer).toBeHidden();
  await expect(expand).toBeFocused();
  // The diagrams' controls are not part of the text, so words after them are highlighted where they were chosen.
  await page
    .locator(".text > section")
    .first()
    .evaluate((section) => {
      const paragraph = [...section.querySelectorAll("p")].find((p) =>
        p.textContent.startsWith("Later prose"),
      )!;
      const range = document.createRange();
      range.setStart(paragraph.firstChild!, 0);
      range.setEnd(paragraph.firstChild!, "Later prose".length);
      getSelection()!.removeAllRanges();
      getSelection()!.addRange(range);
    });
  // Ctrl-click explores them for later, leaving this Concept open.
  await page
    .getByRole("button", { name: "Explore “Later prose” as its own topic" })
    .click({ modifiers: ["ControlOrMeta"] });
  await expect(page.locator(".text mark")).toHaveText("Later prose");
  // The Section is drawn again with its new Highlight, and its diagrams with it.
  await expect(
    page.locator("button.pebble", { hasText: "Later prose" }),
  ).toContainText("Ready to read");
  await expect(page.getByRole("img", { name: "Flowchart" })).toHaveCount(1);
  await expect(expands).toHaveCount(2);
  const concept = `${base}/concepts/${journey.rootId}`;
  const versions = await (await request.get(`${concept}/versions`)).json();
  const refresh = await request.post(`${concept}/refresh`);
  expect(refresh.ok()).toBeTruthy();
  expect(await (await request.get(`${concept}/versions`)).json()).toHaveLength(
    2,
  );
  const restored = await request.post(
    `${concept}/versions/${versions[0].version}/restore`,
  );
  expect(restored.ok()).toBeTruthy();
  const file = await (await request.get(`${base}/export`)).json();
  const imported = await request.post("/api/journeys/import", { data: file });
  expect(imported.ok()).toBeTruthy();
  await page.setViewportSize({ width: 375, height: 720 });
  await page.goto(`/journeys/${(await imported.json()).id}`);
  await expect(expands).toHaveCount(2);
  await expand.click();
  await expect(viewer).toBeVisible();
  await viewer.getByRole("button", { name: "Close" }).click();
  await expect(expand).toBeFocused();
});

test("diagram previews accept simple messages and events and refuse active or oversized content", async ({
  request,
}) => {
  const preview = (text: string) =>
    request.post("/api/diagrams", { data: { text } });
  for (const text of [
    "sequenceDiagram\nReader->>App: Explore\nApp-->>Reader: Reply",
    "timeline\ntitle Events\n235 : Start\n284 : End",
    // Markdown also ends a line at CR LF or a lone CR.
    "flowchart LR\r\nA --> B",
    "flowchart LR\rA --> B",
  ]) {
    const response = await preview(text);
    expect(response.ok()).toBeTruthy();
    const svg: string = await response.json();
    expect(svg).toContain('fill="#f8f9f5"');
    if (text.startsWith("timeline")) {
      // Period and event share a tint, but different dates remain distinct.
      const tints = Array.from(
        svg.matchAll(/<path [^>]*fill="(#[0-9a-f]{6})"/g),
        (match) => match[1],
      );
      expect(tints.filter((tint) => tint === "#d6e9e8")).toHaveLength(2);
      expect(tints.filter((tint) => tint === "#f3e1cd")).toHaveLength(2);
    } else if (text.startsWith("sequenceDiagram")) {
      expect(svg).toContain("stroke-dasharray");
      expect(svg).toContain("Reply");
    } else {
      // Every line was read, however it ended.
      expect(svg).toMatch(/>A<[\s\S]*>B</);
    }
  }
  for (const text of [
    "flowchart LR\n A[unfinished",
    'flowchart LR\n A --> B\nclick A "https://example.invalid"',
    "%%{init: {}}%%\nflowchart LR\n A --> B",
    "flowchart LR\n A[<img>] --> B",
    `timeline\n1 : ${"x".repeat(4000)}`,
  ]) {
    expect((await preview(text)).status()).toBe(400);
  }
});

test("a reader can save, revisit and unlink a Diagram without changing the Section", async ({
  page,
  request,
}) => {
  const { token, id } = await (
    await request.post("/api/me/agent-tokens", {
      data: {
        name: "Diagram author",
        access: "write",
        days: 1,
        includesPersonal: true,
      },
    })
  ).json();
  const name = `Crater ${unique()}`;
  const journey = await callTool(request, token, "start_journey", {
    name,
    sources: ["wikipedia"],
  });
  const fence = [
    "```mermaid",
    "flowchart LR",
    "A[Lava] --> B[Pumice]",
    "```",
  ].join("\n");
  const text = `A volcano 🌋\n\n${fence}\n\nA second example\n\n${fence}`;
  await callTool(request, token, "add_section", {
    journeyId: journey.id,
    conceptId: journey.rootId,
    section: {
      text,
      model: "Diagram model",
      visibility: "personal",
      passages: [],
    },
  });
  await request.delete(`/api/me/agent-tokens/${id}`);
  const base = `/api/journeys/${journey.id}`;
  await page.setViewportSize({ width: 375, height: 760 });
  // The reader has an older copy. The live server has both fences at different offsets.
  await page.route(
    "**/concepts/*/sections",
    async (route) => {
      const response = await route.fetch();
      const sections = await response.json();
      sections[0].text = `Older text.\n\n${sections[0].text}`;
      await route.fulfill({ response, json: sections });
    },
    { times: 1 },
  );
  await page.goto(`/journeys/${journey.id}`);
  const save = page.getByRole("button", { name: "Save as Asset" });
  const assets = page.locator(".journey-assets");
  const close = page.getByRole("tab", { name: "Read" });
  await expect(save).toHaveCount(2);
  await expect(page.getByText("Older text.")).toBeVisible();
  await page.screenshot({ path: test.info().outputPath("before.png") });
  const reload = page.waitForResponse((r) => r.url().endsWith("/sections"));
  await save.last().click();
  await reload;
  await expect(page.getByText("Older text.")).toHaveCount(0);
  await expect(page.getByText(/choose the Diagram again/i)).toBeVisible();
  // Both previews render independently after the Section changes.
  await expect(save).toHaveCount(2);
  for (const status of [201, 200]) {
    const response = page.waitForResponse((r) =>
      r.url().endsWith("/assets/diagrams"),
    );
    await save.last().click();
    const saved = await response;
    expect(saved.status()).toBe(status);
    expect((await saved.json()).derivation.at).toBe(
      text.lastIndexOf("```mermaid"),
    );
    await expect(assets).toContainText("Saved as an Asset");
    await expect(assets).toContainText("Diagram author");
    await expect(assets).toContainText("Diagram model");
    await expect(
      assets.getByRole("button", { name: "Expand diagram" }),
    ).toBeVisible();
    await assets.screenshot({ path: test.info().outputPath("saved.png") });
    await assets.getByRole("button", { name: "Expand diagram" }).click();
    await expect(assets.locator("dialog")).toBeVisible();
    await page.keyboard.press("Escape");
    await expect(assets.locator("dialog")).toBeHidden();
    await expect(assets).toBeVisible();
    await close.click();
  }
  expect(await (await request.get(`${base}/assets`)).json()).toHaveLength(1);
  expect(
    await (
      await request.get(`${base}/concepts/${journey.rootId}/versions`)
    ).json(),
  ).toHaveLength(1);
  // The tab is as it was left, on the Diagram, and the list is one step back.
  await page.getByRole("tab", { name: /^Assets/ }).click();
  await assets.getByRole("button", { name: "All Assets" }).click();
  await assets.getByRole("button", { name: /Flowchart from/ }).click();
  await assets.getByRole("button", { name: "Make public" }).click();
  await expect(assets.getByRole("alert")).toContainText("personal Section");
  await close.click();
  await page.getByRole("button", { name: "Make public" }).click();
  await expect(
    page.getByRole("button", { name: "Make personal" }),
  ).toBeVisible();
  await page.getByRole("tab", { name: /^Assets/ }).click();
  await assets.getByRole("button", { name: "Make public" }).click();
  await expect(
    assets.getByRole("button", { name: "Make personal" }),
  ).toBeVisible();
  const { link } = await (await request.put(`${base}/public`)).json();
  const visitor = await page.context().newPage();
  await visitor.goto(link);
  await visitor.getByRole("tab", { name: /^Assets/ }).click();
  const publicAssets = visitor.locator(".journey-assets");
  await publicAssets.getByRole("button", { name: /Diagram/ }).click();
  await expect(publicAssets.locator("pre")).toContainText(
    "A[Lava] --> B[Pumice]",
  );
  await expect(publicAssets).not.toContainText("Diagram author");
  await expect(
    publicAssets.getByRole("button", { name: "Delete…" }),
  ).toHaveCount(0);
  await visitor.close();
  // Hiding the Section leaves the public Diagram kept from it, and says so.
  await close.click();
  await page.getByRole("button", { name: "Make personal" }).click();
  const hidden = page.getByText("keeps its own setting");
  await expect(hidden).toBeVisible();
  await page.screenshot({ path: test.info().outputPath("hidden.png") });
  await page.getByRole("button", { name: "Make public" }).click();
  await expect(hidden).toHaveCount(0);
  await page.getByRole("tab", { name: /^Assets/ }).click();
  await assets.getByRole("button", { name: `Unlink ${name}` }).click();
  await expect(assets).toContainText("No links yet");
  await close.click();
  await expect(save).toHaveCount(2);
});

test("You saves the writer’s diagram preference and keeps the previous value on refusal", async ({
  page,
}) => {
  await page.setViewportSize({ width: 375, height: 740 });
  let offline = true;
  let refuse = false;
  const writes: boolean[] = [];
  await page.route("**/api/me/automatic-diagram-extraction", async (route) => {
    const request = route.request();
    if (offline) return route.abort();
    if (request.method() === "PUT") {
      const next = request.postDataJSON().enabled;
      writes.push(next);
      if (refuse)
        return route.fulfill({
          status: 400,
          json: { message: "Could not save preference." },
        });
    }
    return route.continue();
  });
  try {
    const you = await openYou(page);
    const setting = you.getByRole("checkbox", {
      name: "Automatically save diagrams as Assets",
    });
    await expect(you.getByRole("alert")).toContainText("reach");
    offline = false;
    await you.getByRole("button", { name: "Try again" }).click();
    await expect(setting).toBeVisible();
    await expect(setting).not.toBeChecked();
    expect(writes).toEqual([]);
    await setting.click();
    await expect(setting).toBeChecked();
    await you.screenshot({
      path: test.info().outputPath("diagram-preference.png"),
    });
    await page.keyboard.press("Escape");
    await openYou(page);
    await expect(setting).toBeChecked();
    refuse = true;
    await setting.click();
    await expect(you.getByRole("alert")).toContainText(
      "Could not save preference.",
    );
    await expect(setting).toBeChecked();
    refuse = false;
    await setting.click();
    await expect(setting).not.toBeChecked();
    await expect(you.getByRole("alert")).toHaveCount(0);
    expect(writes).toEqual([true, false, false]);
  } finally {
    await page.request.put("/api/me/automatic-diagram-extraction", {
      data: { enabled: false },
    });
  }
});

test("automatic extraction follows the writer for new MCP Sections only", async ({
  page,
  request,
}) => {
  const preference = "/api/me/automatic-diagram-extraction";
  const { enabled } = await (await request.get(preference)).json();
  const tokens: string[] = [];
  async function issue(includesPersonal: boolean) {
    const response = await request.post("/api/me/agent-tokens", {
      data: {
        name: `Writer ${unique()}`,
        access: "write",
        days: 1,
        includesPersonal,
      },
    });
    expect(response.ok()).toBe(true);
    const { token, id } = await response.json();
    tokens.push(id);
    return token;
  }
  try {
    const writer = await issue(true);
    const limited = await issue(false);
    const journey = await callTool(request, writer, "start_journey", {
      name: `Granite ${unique()}`,
      sources: ["wikipedia"],
    });
    const journeyId = journey.id;
    const list = (token: string) =>
      callTool(request, token, "list_assets", { journeyId });
    const write = async (label: string) => {
      const text = [
        "```mermaid",
        "flowchart LR",
        `A[Magma] --> B[${label}]`,
        "```",
      ].join("\n");
      await callTool(request, writer, "add_section", {
        journeyId,
        conceptId: journey.rootId,
        section: {
          text,
          model: "Diagram model",
          visibility: "personal",
          passages: [],
        },
      });
    };
    const you = await openYou(page);
    const toggle = you.getByRole("checkbox", {
      name: "Automatically save diagrams as Assets",
    });
    await expect(toggle).not.toBeChecked();
    await write("Before");
    await toggle.click();
    await expect(toggle).toBeChecked();
    await openYou(page);
    await expect(toggle).toBeChecked();
    expect(await list(writer)).toEqual([]);
    const reading = await page.context().newPage();
    await reading.goto(`/journeys/${journeyId}`);
    const tab = reading.getByRole("tab", { name: /^Assets/ });
    await expect(tab).toHaveText("Assets");
    await write("During");
    // The count follows what is written while the journey is open.
    await expect(tab).toHaveText("Assets1", { timeout: 20_000 });
    await reading.close();
    const saved = await list(writer);
    expect(saved).toHaveLength(1);
    expect(saved[0]).toMatchObject({
      kind: "Diagram",
      visibility: "personal",
      text: expect.stringContaining("B[During]"),
      concepts: [{ id: journey.rootId }],
    });
    expect(await list(limited)).toEqual([]);
    await toggle.click();
    await expect(toggle).not.toBeChecked();
    await write("After");
    expect(await list(writer)).toEqual(saved);
    const exported = await (
      await request.get(`/api/journeys/${journeyId}/export`)
    ).json();
    const imported = await request.post("/api/journeys/import", {
      data: exported,
    });
    expect(imported.ok()).toBe(true);
    const copy = await imported.json();
    const restored = await (
      await request.get(`/api/journeys/${copy.id}/assets`)
    ).json();
    expect(restored).toHaveLength(1);
    expect(restored[0]).toMatchObject({
      kind: "Diagram",
      visibility: "personal",
      text: saved[0].text,
      concepts: [{ id: copy.rootId }],
      derivation: { model: "Diagram model" },
    });
    const sections = await (
      await request.get(
        `/api/journeys/${journeyId}/concepts/${journey.rootId}/sections`,
      )
    ).json();
    expect(sections.map((s: { text: string }) => s.text)).toEqual(
      ["Before", "During", "After"].map((label) =>
        expect.stringContaining(`B[${label}]`),
      ),
    );
  } finally {
    await request.put(preference, { data: { enabled } });
    for (const id of tokens) await request.delete(`/api/me/agent-tokens/${id}`);
  }
});
