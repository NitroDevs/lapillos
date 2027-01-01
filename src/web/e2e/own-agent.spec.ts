import {
  expect,
  test,
  type APIRequestContext,
  type Page,
  type TestInfo,
} from "@playwright/test";

// Explore left to the reader's own agent (docs/explore-with-your-own-agent.md). The test stands in for
// the agent, with its token and its tools.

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
  const body = await response.text();
  const json = /^data: (.*)$/m.exec(body)?.[1] ?? body;
  const said = JSON.parse(json) as { result: { content: { text: string }[] } };
  return JSON.parse(said.result.content[0].text);
}

/** Keeps how it looks with the report, passed or not. */
const picture = async (page: Page, info: TestInfo, name: string) =>
  info.attach(name, {
    body: await page.screenshot(),
    contentType: "image/png",
  });

for (const phone of [false, true]) {
  test(`Explore goes to the reader's own agent, which writes it, and can be cancelled (${phone ? "phone" : "desktop"})`, async ({
    page,
    request,
  }, info) => {
    const { token, id: tokenId } = (await (
      await request.post("/api/me/agent-tokens", {
        data: { name: "Claude Code", access: "write", days: 1 },
      })
    ).json()) as { token: string; id: string };
    const name = `Kelp ${Date.now().toString(36)}`;
    const journey = await callTool(request, token, "start_journey", { name });
    const section = (text: string) => ({
      text,
      model: "claude",
      visibility: "public",
      passages: [],
    });
    await callTool(request, token, "add_section", {
      journeyId: journey.id,
      conceptId: journey.rootId,
      section: section("Kelp is a brown seaweed."),
      summary: "A brown seaweed",
    });
    await callTool(request, token, "add_concept", {
      journeyId: journey.id,
      parentId: journey.rootId,
      name: "Sea urchin",
      why: "What eats kelp",
    });

    if (phone) await page.setViewportSize({ width: 390, height: 844 });
    await page.goto(`/journeys/${journey.id}`);
    await page
      .getByRole("button", { name: phone ? "Map" : "Whole map", exact: true })
      .click();
    if (phone) {
      await page.getByRole("button", { name: /^Map options/ }).click();
    }
    await picture(page, info, "choice");
    await page.getByRole("checkbox", { name: "My agent" }).check();
    const panel = page.getByRole("region", { name: "Your agent" });
    const topic = page.locator(".face.topic", { hasText: "Sea urchin" });

    // Pressed, it waits for the agent, and the map stays.
    await topic.click();
    await expect(panel).toContainText("Sea urchin Waiting for your agent…");
    await expect(topic).toContainText("Waiting for your agent…");
    await expect(page.locator(".card")).toHaveCount(0);
    await picture(page, info, "waiting");
    const list = panel.getByRole("group", { name: "Agent asks" });
    await list.focus();
    await expect(
      list.evaluate((el) =>
        el.dispatchEvent(
          new KeyboardEvent("keydown", {
            key: "ArrowDown",
            bubbles: true,
            cancelable: true,
          }),
        ),
      ),
    ).resolves.toBe(true);
    await expect(list).toBeFocused();
    await panel.locator("summary").click();
    await expect(
      panel.getByRole("button", { name: "Cancel Sea urchin" }),
    ).toBeHidden();
    await panel.locator("summary").click();

    await panel.getByRole("button", { name: "Cancel Sea urchin" }).click();
    await expect(panel).toContainText("Sea urchin Cancelled.");
    await expect(topic).toContainText("What eats kelp");

    // A failed Ask must still be visible with the list folded away.
    await panel.locator("summary").click();
    await page.route("**/askAgent", (route) => route.abort(), { times: 1 });
    await topic.click();
    await expect(panel.getByRole("alert")).toBeVisible();
    await panel.locator("summary").click();

    // Asked again, the agent takes it and writes it.
    await topic.click();
    await expect(panel).toContainText("Waiting for your agent…");
    const taken = await callTool(request, token, "take_ask", {});
    await expect(panel).toContainText("Sea urchin Claude Code is writing…");
    await callTool(request, token, "report_ask", {
      askId: taken.askId,
      done: 1,
      of: 2,
      note: "Reading about grazing [source](/kelp)",
    });
    await expect(panel).toContainText("1 of 2. Reading about grazing");
    await expect(
      panel.getByRole("progressbar", { name: "Sea urchin" }),
    ).toHaveJSProperty("position", 0.5);
    await expect(panel).toContainText("[source](/kelp)");
    await expect(panel.getByRole("link")).toHaveCount(0);
    await picture(page, info, "writing");
    await callTool(request, token, "add_section", {
      journeyId: taken.journeyId,
      conceptId: taken.conceptIds[0],
      section: section("Urchins graze on kelp holdfasts."),
      summary: "A spiny grazer",
    });
    await callTool(request, token, "finish_ask", {
      askId: taken.askId,
      outcome: "done",
    });
    await expect(panel).toContainText("Sea urchin Claude Code wrote it.");
    await picture(page, info, "done");
    await panel.getByRole("button", { name: "Open Sea urchin" }).click();
    await expect(page.locator(".card")).toContainText(
      "Urchins graze on kelp holdfasts.",
    );
    if (phone) await expect(panel).toBeHidden();
    await picture(page, info, "open");

    await request.delete(`/api/me/agent-tokens/${tokenId}`);
  });
}

test("with the reader's agent chosen, a new journey's start waits for it, and the in-app model can take over", async ({
  page,
  request,
}) => {
  const started = (await (
    await request.post("/api/journeys", {
      data: { concept: `Coral ${Date.now().toString(36)}` },
    })
  ).json()) as { id: string; rootId: string };
  await page.addInitScript(() =>
    localStorage.setItem("lapillos.exploreWithAgent", "true"),
  );
  // The first answer is lost: that isn't taken for a no.
  let asked = 0;
  await page.route("**/api/me", (route) =>
    asked++ === 0 ? route.abort() : route.continue(),
  );

  await page.goto(`/journeys/${started.id}`);
  const panel = page.getByRole("region", { name: "Your agent" });
  await expect(panel).toContainText("Waiting for your agent…");
  await expect(panel).toContainText("No agent is listening.");
  await expect(page.locator(".card")).toHaveCount(0);

  // Back to the in-app model: it writes the start, and the ask is cancelled.
  await page.getByRole("checkbox", { name: "My agent" }).uncheck();
  await page.locator(".face", { hasText: "Coral" }).click();
  await expect(page.locator(".card")).toContainText("scripted model");
  await expect
    .poll(async () => {
      const { asks } = (await (await request.get("/api/me/asks")).json()) as {
        asks: { journeyId: string; state: string }[];
      };
      return asks.find((a) => a.journeyId === started.id)?.state;
    })
    .toBe("cancelled");
});

test("a choice of the reader's agent from before does nothing once the server has it off", async ({
  page,
  request,
}) => {
  const started = (await (
    await request.post("/api/journeys", {
      data: { concept: `Sponge ${Date.now().toString(36)}` },
    })
  ).json()) as { id: string };
  await page.addInitScript(() =>
    localStorage.setItem("lapillos.exploreWithAgent", "true"),
  );
  await page.route("**/api/me", async (route) => {
    const response = await route.fetch();
    const me = (await response.json()) as { mcp: object };
    await route.fulfill({
      response,
      json: { ...me, mcp: { ...me.mcp, asks: false } },
    });
  });

  await page.goto(`/journeys/${started.id}`);
  await expect(page.locator(".card")).toContainText("scripted model");
  await expect(page.getByRole("region", { name: "Your agent" })).toHaveCount(0);
  await expect(page.getByRole("checkbox", { name: "My agent" })).toHaveCount(0);
});

test("the reader's agent answers on the open Concept and adds Related Topics", async ({
  page,
  request,
}, info) => {
  test.slow();
  const { token, id: tokenId } = await (
    await request.post("/api/me/agent-tokens", {
      data: { name: "Codex", access: "write", days: 1 },
    })
  ).json();
  const tool = (name: string, args: Record<string, unknown>) =>
    callTool(request, token, name, args);
  const { id: journeyId, rootId: conceptId } = await tool("start_journey", {
    name: `Obsidian ${Date.now()}`,
  });
  const write = (text: string, askId?: string) =>
    tool("add_section", {
      journeyId,
      conceptId,
      askId,
      section: { text, model: "test", visibility: "public", passages: [] },
    });
  await write("Obsidian is volcanic glass.");
  await page.addInitScript(() =>
    localStorage.setItem("lapillos.exploreWithAgent", "true"),
  );
  await page.setViewportSize({ width: 1600, height: 900 });
  await page.goto(`/journeys/${journeyId}`);
  const card = page.locator(".card");
  const question = card.getByRole("textbox", {
    name: "Ask a question about this",
  });
  const status = card.locator(".agent-follow-up");
  const paid: string[] = [];
  page.on("request", (req) => {
    if (/\/(question|moreTopics|tellMeMore)$/.test(req.url()))
      paid.push(req.url());
  });
  await question.fill("Why is it dark?");
  await question.press("Enter");
  await expect(status).toContainText("Waiting for your agent");
  const choice = page.getByRole("checkbox", { name: "My agent" });
  await choice.uncheck();
  await status.getByRole("button", { name: "Cancel" }).click();
  await expect(status).toBeHidden();
  await expect(question).toHaveValue("Why is it dark?");
  await choice.check();
  await expect(status).toContainText("Cancelled");
  await page.setViewportSize({ width: 390, height: 844 });

  for (const kind of ["question", "tellMeMore", "moreTopics"]) {
    if (kind === "question") await question.press("Enter");
    else
      await card
        .getByRole("button", {
          name: kind === "tellMeMore" ? "Tell me more" : "More topics",
        })
        .click();
    await expect(status).toContainText("Waiting for your agent");
    const taken = await tool("take_ask", {});
    expect(taken.kind).toBe(kind);
    const askId = taken.askId;
    if (kind === "moreTopics") {
      await tool("add_concept", {
        journeyId,
        parentId: conceptId,
        askId,
        name: "Pumice",
        why: "Another volcanic glass",
      });
    } else {
      if (kind === "question") expect(taken.question).toBe("Why is it dark?");
      await write(
        kind === "question"
          ? "Iron oxides affect colour."
          : "### Fracture\n\nIt breaks into sharp edges.",
        askId,
      );
    }
    await tool("finish_ask", { askId, outcome: "done" });
    await expect(status).toContainText("Codex wrote it.");
    if (kind === "question") {
      await expect(
        card.getByRole("heading", { name: "Why is it dark?" }),
      ).toBeVisible();
      await expect(question).toHaveValue("");
      await picture(page, info, "answer");
    } else
      await expect(card).toContainText(
        kind === "tellMeMore" ? "sharp edges" : "Pumice",
      );
  }
  expect(paid).toEqual([]);
  await request.delete(`/api/me/agent-tokens/${tokenId}`);
});

test("Find dates follows Events between reports and keeps them on cancellation", async ({
  page,
  request,
}) => {
  const { token, id: tokenId } = await (
    await request.post("/api/me/agent-tokens", {
      data: { name: "Calendar", access: "write", days: 1 },
    })
  ).json();
  const tool = (name: string, args: Record<string, unknown>) =>
    callTool(request, token, name, args);
  const journey = await tool("start_journey", { name: "Assembly" });
  const journeyId = journey.id;
  const conceptId = journey.rootId;
  await tool("add_section", {
    journeyId,
    conceptId,
    section: {
      text: "The first assembly met in 1619.",
      model: "test",
      visibility: "public",
      passages: [],
    },
    summary: "An assembly",
  });
  await page.goto(`/journeys/${journeyId}`);
  await page.getByRole("button", { name: "Whole map", exact: true }).click();
  const find = page.getByRole("button", { name: "Find dates" });
  await find.click();
  const panel = page.getByRole("region", { name: "Your agent" });
  await expect(panel).toContainText("Find dates Waiting");
  const { askId, kind } = await tool("take_ask", {});
  expect(kind).toBe("dates");
  await tool("report_ask", { askId, done: 1, of: 2 });
  await expect(panel).toContainText("Calendar is finding dates… 1 of 2");
  const first = { name: "First meeting", date: "1619", visibility: "public" };
  const date = (events: (typeof first)[]) =>
    tool("set_timeline", {
      journeyId,
      askId,
      model: "test",
      concepts: [{ conceptId, events }],
    });
  await date([first]);
  await page.getByRole("button", { name: "Timeline", exact: true }).click();
  await expect(page.locator(".timeline-list")).toContainText("First meeting");
  // Let the opening refresh finish. No new progress report or view switch triggers the next one.
  await page.waitForResponse(`**/journeys/${journeyId}/timeline`, {
    timeout: 5000,
  });
  await date([first, { ...first, name: "Second meeting", date: "1620" }]);
  await expect(page.locator(".timeline-list")).toContainText("Second meeting");
  await page.locator(".find-dates").getByText("Cancel").click();
  await expect(page.locator(".find-dates")).toContainText("Cancelled.");
  await expect(page.locator(".timeline-list")).toContainText("First meeting");
  await find.click();
  const status = page.locator(".find-dates");
  await expect(status).toContainText("Waiting for your agent");
  const next = await tool("take_ask", {});
  const note = "No more dates in [Assembly](/assembly).";
  await tool("finish_ask", { askId: next.askId, outcome: "done", note });
  await expect(status).toContainText(note);
  await expect(status.getByRole("link")).toHaveCount(0);
  await expect(find).toBeEnabled();
  // With My agent unchecked the finished Ask still has a live presence indicator.
  await page.waitForResponse("**/api/me/asks", { timeout: 13000 });
  await request.delete(`/api/me/agent-tokens/${tokenId}`);
});
