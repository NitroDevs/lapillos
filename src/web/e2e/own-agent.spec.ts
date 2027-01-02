import { expect, test, type Page, type TestInfo } from "@playwright/test";
import { callTool } from "./callTool";
import { chooseInTopic } from "./card";

// Explore left to the reader's own agent (docs/explore-with-your-own-agent.md). The test stands in for
// the agent, with its token and its tools.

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
      section: { text, model: "test", passages: [] },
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
      passages: [],
    },
    summary: "An assembly",
  });
  await page.addInitScript(() =>
    localStorage.setItem("lapillos.exploreWithAgent", "true"),
  );
  await page.goto(`/journeys/${journeyId}`);
  await page.getByRole("button", { name: "Whole map", exact: true }).click();
  const find = page.getByRole("button", { name: "Find dates" });
  await find.click();
  const panel = page.getByRole("region", { name: "Your agent" });
  await expect(panel).toContainText("Find dates Waiting");
  const { askId, kind, material } = await tool("take_ask", {});
  expect(kind).toBe("dates");
  const readSectionIds = material.concepts[0].sectionIds;
  await tool("report_ask", { askId, done: 1, of: 2 });
  await expect(panel).toContainText("Calendar is finding dates… 1 of 2");
  const first = { name: "First meeting", date: "1619" };
  const date = (events: (typeof first)[]) =>
    tool("set_timeline", {
      journeyId,
      askId,
      model: "test",
      concepts: [{ conceptId, events, readSectionIds }],
    });
  await date([first]);
  await page.getByRole("button", { name: "Timeline", exact: true }).click();
  await expect(page.locator(".timeline-list")).toContainText("First meeting");
  // Let the opening refresh finish. No new progress report or view switch triggers the next one.
  await page.waitForResponse(`**/journeys/${journeyId}/timeline`, {
    timeout: 5000,
  });
  await date([{ ...first, name: "Second meeting", date: "1620" }]);
  await expect(page.locator(".timeline-list")).toContainText("Second meeting");
  await page.locator(".find-dates").getByText("Cancel").click();
  await expect(page.locator(".find-dates")).toContainText("Cancelled.");
  await expect(page.locator(".timeline-list")).toContainText("First meeting");
  // Only text that wasn't read yet is asked for.
  await tool("add_section", {
    journeyId,
    conceptId,
    section: { text: "It met often.", model: "test", passages: [] },
  });
  await find.click();
  const status = page.locator(".find-dates");
  await expect(status).toContainText("Waiting for your agent");
  const next = await tool("take_ask", {});
  expect(next.material.concepts[0].sectionIds).toHaveLength(1);
  await tool("set_timeline", {
    journeyId,
    askId: next.askId,
    model: "test",
    concepts: [
      {
        conceptId,
        events: [],
        readSectionIds: next.material.concepts[0].sectionIds,
      },
    ],
  });
  const note = "No more dates in [Assembly](/assembly).";
  await tool("finish_ask", { askId: next.askId, outcome: "done", note });
  await expect(status).toContainText(note);
  await expect(status.getByRole("link")).toHaveCount(0);
  await expect(find).toBeEnabled();
  // With My agent unchecked the finished Ask still has a live presence indicator.
  await page.getByRole("button", { name: "Map", exact: true }).click();
  await page.getByRole("button", { name: /^Map options/ }).click();
  await page.getByRole("checkbox", { name: "My agent" }).uncheck();
  await page.waitForResponse("**/api/me/asks", { timeout: 13000 });
  await request.delete(`/api/me/agent-tokens/${tokenId}`);
});

test("the reader's agent makes topics of the text, writes it afresh, and ties merged topics together", async ({
  page,
  request,
}, info) => {
  test.slow();
  const { token, id: tokenId } = await (
    await request.post("/api/me/agent-tokens", {
      data: { name: "Claude Code", access: "write", days: 1 },
    })
  ).json();
  const tool = (name: string, args: Record<string, unknown>) =>
    callTool(request, token, name, args);
  const { id: journeyId, rootId } = await tool("start_journey", {
    name: `Basalt ${Date.now().toString(36)}`,
  });
  const part = (text: string) => ({ text, model: "test", passages: [] });
  const write = (conceptId: string, text: string, askId?: string) =>
    tool("add_section", { journeyId, conceptId, askId, section: part(text) });
  const add = async (
    parentId: string,
    name: string,
    askId?: string,
  ): Promise<string> =>
    (await tool("add_concept", { journeyId, parentId, name, why: "", askId }))
      .conceptId;
  const finish = (askId: string) =>
    tool("finish_ask", { askId, outcome: "done" });
  await write(rootId, "Basalt cools into tall columns.");
  await write(rootId, "### Colour\n\nIron makes it dark.");
  const columns = await add(rootId, "Columnar jointing");
  await write(columns, "Cooling rock shrinks and cracks.");
  const same = await add(rootId, "Basalt columns");
  await write(same, "They stand in rows.");
  const beyond = await add(same, "Giant’s Causeway");
  await write(beyond, "A coast of columns.");

  await page.addInitScript(() =>
    localStorage.setItem("lapillos.exploreWithAgent", "true"),
  );
  // Nothing here may ask the in-app model.
  const paid: string[] = [];
  page.on("request", (req) => {
    if (
      /\/(explore|highlight|ownTopic|refresh|tieTogether)(\?|$)/.test(req.url())
    )
      paid.push(req.url());
  });
  await page.setViewportSize({ width: 1600, height: 900 });
  await page.goto(`/journeys/${journeyId}?concept=${rootId}`);
  const card = page.locator(".card");
  const status = card.locator(".agent-follow-up");
  const text = card.locator(".text > section");
  await expect(text).toHaveCount(2);

  // Words highlighted in the text: the agent names the topic and writes it.
  await text
    .first()
    .getByText("Basalt cools into tall columns.")
    .evaluate((p) => getSelection()!.selectAllChildren(p));
  await card.getByRole("button", { name: /^Explore “Basalt cools/ }).click();
  await expect(status).toContainText("Waiting for your agent");
  await expect(
    card.getByRole("button", { name: "Explore this as its own topic" }),
  ).toBeDisabled();
  let ask = await tool("take_ask", {});
  expect(ask.kind).toBe("highlight");
  expect(ask.material.highlight).toBe("Basalt cools into tall columns.");
  const cooling = await add(rootId, "Cooling lava", ask.askId);
  await expect(
    page.getByRole("button", {
      name: "Cooling lava Claude Code is writing…",
    }),
  ).toBeVisible();
  await write(cooling, "Lava loses heat from its edges.", ask.askId);
  await finish(ask.askId);
  await expect(status).toContainText("Claude Code wrote it.");
  await expect(card.getByRole("link", { name: /^Basalt cools/ })).toBeVisible();
  await picture(page, info, "highlight");
  await status.getByRole("button", { name: "Open" }).click();
  await expect(
    page.getByRole("article", { name: "Cooling lava" }),
  ).toContainText("Lava loses heat from its edges.");
  await page.goto(`/journeys/${journeyId}?concept=${rootId}`);
  await expect(text).toHaveCount(2);

  // A whole Section.
  await card
    .getByRole("button", { name: "Explore this as its own topic" })
    .click();
  await expect(status).toContainText("Waiting for your agent");
  ask = await tool("take_ask", {});
  expect(ask.kind).toBe("ownTopic");
  await write(
    await add(rootId, "Iron oxides", ask.askId),
    "They colour rock.",
    ask.askId,
  );
  await finish(ask.askId);
  await expect(
    card.getByRole("button", { name: "Go to Iron oxides" }),
  ).toBeVisible();

  // The whole text, with what it was kept.
  await chooseInTopic(card, "Write afresh");
  await expect(status).toContainText("Write afresh · Waiting for your agent");
  ask = await tool("take_ask", {});
  expect(ask.kind).toBe("refresh");
  const { version } = await tool("read_concept", {
    journeyId,
    conceptId: rootId,
  });
  await tool("rewrite_concept", {
    journeyId,
    conceptId: rootId,
    askId: ask.askId,
    version,
    sections: [part("Basalt is a dark lava rock."), part("Its iron darkens.")],
  });
  await finish(ask.askId);
  await expect(card).toContainText("Basalt is a dark lava rock.");
  await expect(card.getByRole("heading", { name: "Colour" })).toBeVisible();
  await expect(
    card.getByRole("button", { name: "An earlier version" }),
  ).toBeVisible();
  await picture(page, info, "afresh");

  // Merged, with a Section on the new links, while the server hasn't said yet whether it takes asks: that isn't taken for
  // a no. What the agent declines can be asked for again.
  await page.route("**/api/me", (route) => route.abort());
  await page.goto(`/journeys/${journeyId}?concept=${columns}`);
  await expect(card).toContainText("Cooling rock shrinks and cracks.");
  await chooseInTopic(card, "Merge with another Concept…");
  const dialog = page.getByRole("dialog");
  await dialog
    .getByLabel("The other one")
    .selectOption({ label: "Basalt columns" });
  await dialog.getByRole("radio", { name: /^Add a Section/ }).check();
  await dialog.getByRole("button", { name: "Merge" }).click();
  const again = card.getByRole("button", { name: "Add the Section again" });
  await expect(again).toBeDisabled();
  await page.unroute("**/api/me");
  await expect(again).toBeEnabled({ timeout: 15_000 });
  await again.click();
  await expect(again).toHaveCount(0);
  await expect(status).toContainText("Its new links · Waiting for your agent");
  ask = await tool("take_ask", {});
  await tool("finish_ask", { askId: ask.askId, outcome: "declined" });
  await status.getByRole("button", { name: "Ask again" }).click();
  await expect(status).toContainText("Waiting for your agent");
  ask = await tool("take_ask", {});
  expect(ask.kind).toBe("tieTogether");
  expect(
    ask.material.links.map((l: { conceptId: string }) => l.conceptId),
  ).toEqual([beyond]);
  await write(
    ask.conceptIds[0],
    "### On the coast\n\nThe Causeway shows it.",
    ask.askId,
  );
  await finish(ask.askId);
  await expect(card).toContainText("The Causeway shows it.");

  expect(paid).toEqual([]);
  await request.delete(`/api/me/agent-tokens/${tokenId}`);
});

test("the reader's agent builds Bridges, tries another in place of one, and says when there is no way", async ({
  page,
  request,
}, info) => {
  test.slow();
  const { token, id: tokenId } = await (
    await request.post("/api/me/agent-tokens", {
      data: { name: "Claude Code", access: "write", days: 1 },
    })
  ).json();
  const tool = (name: string, args: Record<string, unknown>) =>
    callTool(request, token, name, args);
  const root = `Kelp ${Date.now().toString(36)}`;
  const { id: journeyId, rootId } = await tool("start_journey", { name: root });
  const write = (conceptId: string) =>
    tool("add_section", {
      journeyId,
      conceptId,
      section: { text: "Something true.", model: "test", passages: [] },
    });
  await write(rootId);
  const { conceptId: otter } = await tool("add_concept", {
    journeyId,
    parentId: rootId,
    name: "Sea otter",
    why: "",
  });
  await write(otter);
  const build = (askId: string, names: string[], from?: string) =>
    tool("add_bridge", {
      journeyId,
      askId,
      from,
      hops: names.map((name) => ({ name, label: "leads to", why: "" })),
    });
  const finish = (askId: string, outcome: string, note?: string) =>
    tool("finish_ask", { askId, outcome, note });

  await page.addInitScript(() =>
    localStorage.setItem("lapillos.exploreWithAgent", "true"),
  );
  // Nothing here may ask the in-app model.
  const paid: string[] = [];
  page.on("request", (req) => {
    if (/\/(bridge|bridges)(\/more)?$/.test(new URL(req.url()).pathname))
      paid.push(req.url());
  });
  await page.setViewportSize({ width: 1600, height: 900 });
  await page.goto(`/journeys/${journeyId}?concept=${rootId}`);
  const stone = (name: string) => page.locator(".stone", { hasText: name });
  const agentPanel = page.getByRole("region", { name: "Your agent" });
  const bridges = page.getByRole("complementary", { name: /^Build a bridge/ });
  const bar = page.getByRole("region", { name: "Bridge", exact: true });

  // A Loose topic: cancelled first, then no way, then further, from where the agent picks.
  await page.getByRole("button", { name: /^Build a bridge/ }).click();
  const topic = bridges.getByRole("textbox", { name: "Topic", exact: true });
  await topic.fill("Jazz");
  await topic.press("Enter");
  await bridges.locator("label", { hasText: "Close" }).click();
  await bridges.getByRole("button", { name: "Bridge it" }).click();
  await expect(bridges).toContainText("Waiting for your agent…");
  await picture(page, info, "waiting");
  await bridges
    .getByRole("button", { name: "Cancel the bridge to Jazz" })
    .click();
  await bridges.getByRole("button", { name: "Bridge it" }).click();
  await bridges.locator("label", { hasText: "Close" }).click();
  await bridges.getByRole("button", { name: "Bridge it" }).click();
  await expect(bridges).toContainText("Waiting for your agent…");
  let taken = await tool("take_ask", {});
  expect(taken.material.bridge).toMatchObject({ to: "Jazz", mostHops: 2 });
  await expect(bridges).toContainText("Claude Code is looking for a way…");
  await finish(taken.askId, "declined", "Nothing so short is true.");
  await expect(bridges.getByRole("alert")).toContainText(
    "Claude Code found no way. Nothing so short is true.",
  );
  await picture(page, info, "no-way");
  await bridges.getByRole("button", { name: "Reach further" }).click();
  await expect(bridges).toContainText("Waiting for your agent…");
  taken = await tool("take_ask", {});
  expect(taken.material.bridge.mostHops).toBe(4);
  await build(taken.askId, ["Percussion", "Jazz"], rootId);
  await finish(taken.askId, "done");
  await expect(stone("Percussion")).toBeVisible();
  await expect(bridges).toContainText("No topics are waiting for a bridge.");
  await bridges.getByRole("button", { name: "Close Build a bridge" }).click();
  await agentPanel.getByRole("button", { name: "Show Bridge to Jazz" }).click();
  await expect(bar).toContainText(`Bridge from ${root} to Jazz`);

  // Another in its place, which stays while the agent looks, with the reader at a topic that goes.
  await bar.getByRole("button", { name: "Try another" }).click();
  await expect(bar).toContainText("Waiting for your agent…");
  await expect(
    bar.getByRole("button", { name: "Remove bridge" }),
  ).toBeDisabled();
  await picture(page, info, "another");
  taken = await tool("take_ask", {});
  expect(taken.material.bridge.replaces).toEqual(["Percussion"]);
  await expect(stone("Percussion")).toBeVisible();
  await build(taken.askId, ["Syncopation", "Jazz"]);
  await finish(taken.askId, "done");
  await expect(stone("Syncopation")).toBeVisible();
  await expect(stone("Percussion")).toHaveCount(0);
  await expect(stone("Jazz")).toHaveCount(1);
  await picture(page, info, "replaced");

  // Between two Concepts, with a steer.
  await page.getByRole("button", { name: /^Build a bridge/ }).click();
  await bridges.getByRole("tab", { name: "Between two" }).click();
  await bridges.getByRole("combobox", { name: /^From/ }).selectOption(rootId);
  await bridges.getByRole("combobox", { name: /^To/ }).selectOption(otter);
  await bridges.getByLabel(/The way you’d like/).fill("by way of urchins");
  await bridges.getByRole("button", { name: "Bridge them" }).click();
  await expect(bridges).toContainText("Waiting for your agent…");
  taken = await tool("take_ask", {});
  expect(taken.material.bridge.why).toBe("by way of urchins");
  await build(taken.askId, ["Sea urchin", "Sea otter"]);
  await finish(taken.askId, "done");
  await expect(stone("Sea urchin")).toBeVisible();
  await expect(
    bridges.getByRole("button", { name: "Bridge them" }),
  ).toBeVisible();

  expect(paid).toEqual([]);
  await request.delete(`/api/me/agent-tokens/${tokenId}`);
});

test("the reader's agent writes a whole Bridge in order, can be stopped, and goes on with the rest", async ({
  page,
  request,
}, info) => {
  test.slow();
  const { token, id: tokenId } = await (
    await request.post("/api/me/agent-tokens", {
      data: { name: "Claude Code", access: "write", days: 1 },
    })
  ).json();
  const tool = (name: string, args: Record<string, unknown>) =>
    callTool(request, token, name, args);
  const root = `Kelp ${Date.now().toString(36)}`;
  const { id: journeyId, rootId } = await tool("start_journey", { name: root });
  const write = (conceptId: string, text: string, askId?: string) =>
    tool("add_section", {
      journeyId,
      conceptId,
      askId,
      section: { text, model: "test", passages: [] },
      summary: text,
    });
  await write(rootId, "Kelp is a brown seaweed.");
  const loose = (await (
    await request.post(`/api/journeys/${journeyId}/loose-topics`, {
      data: { name: "Jazz" },
    })
  ).json()) as { id: string };
  await request.post(`/api/journeys/${journeyId}/askBridge`, {
    data: { looseTopic: loose.id, from: rootId, reach: "middling" },
  });
  const building = await tool("take_ask", {});
  const { conceptIds: stones } = (await tool("add_bridge", {
    journeyId,
    askId: building.askId,
    hops: ["Percussion", "Rhythm", "Jazz"].map((name) => ({
      name,
      label: "leads to",
      why: "",
    })),
  })) as { conceptIds: string[] };
  await tool("finish_ask", { askId: building.askId, outcome: "done" });

  await page.addInitScript(() =>
    localStorage.setItem("lapillos.exploreWithAgent", "true"),
  );
  // Nothing here may ask the in-app model.
  const paid: string[] = [];
  page.on("request", (req) => {
    if (/\/(write|explore)$/.test(new URL(req.url()).pathname))
      paid.push(req.url());
  });
  await page.setViewportSize({ width: 1600, height: 900 });
  await page.goto(`/journeys/${journeyId}?concept=${rootId}`);
  const stone = (name: string) => page.locator(".stone", { hasText: name });
  const agentPanel = page.getByRole("region", { name: "Your agent" });
  const bar = page.getByRole("region", { name: "Bridge", exact: true });
  const press = bar.getByRole("button", { name: "Write the bridge" });
  await agentPanel
    .getByRole("button", { name: /^Show Bridge .*to Jazz$/ })
    .click();

  // How a look for another way ended gives way to how the writing goes, below.
  await bar.getByRole("button", { name: "Try another" }).click();
  const another = await tool("take_ask", {});
  await tool("finish_ask", {
    askId: another.askId,
    outcome: "declined",
    note: "This is the best.",
  });
  await expect(bar).toContainText(
    "Claude Code found no way. This is the best.",
  );

  // Pressed, it waits, and nothing else can be done to the Bridge.
  await press.click();
  await expect(bar).toContainText("Waiting for your agent…");
  await expect(press).toBeDisabled();
  await expect(
    bar.getByRole("button", { name: "Remove bridge" }),
  ).toBeDisabled();
  await expect(agentPanel).toContainText("Write the bridge to Jazz");
  await picture(page, info, "waiting");

  // Each topic shows its text as it is written.
  let taken = await tool("take_ask", {});
  expect(taken.kind).toBe("writeBridge");
  expect(taken.conceptIds).toEqual(stones);
  await expect(bar).toContainText("Claude Code is writing…");
  await expect(stone("Percussion")).toContainText("Claude Code is writing…");
  await expect(stone("Rhythm")).toContainText(
    "Your agent writes it after the one before.",
  );
  await write(stones[0], "Drums keep time.", taken.askId);
  await expect(bar).toContainText("1 of 3.");
  await expect(stone("Percussion")).toContainText("Drums keep time.");
  await expect(stone("Rhythm")).toContainText("Claude Code is writing…");
  await picture(page, info, "writing");

  // Stopped, what it wrote stays, and the rest is asked for again.
  await bar.getByRole("button", { name: "Cancel", exact: true }).click();
  await expect(press).toBeEnabled();
  await expect(stone("Percussion")).toContainText("Drums keep time.");
  await press.click();
  await expect(bar).toContainText("Waiting for your agent…");
  taken = await tool("take_ask", {});
  expect(taken.conceptIds).toEqual(stones.slice(1));
  await tool("finish_ask", {
    askId: taken.askId,
    outcome: "failed",
    note: "My search is down.",
  });
  await expect(bar).toContainText(
    "Claude Code didn’t write all of it. My search is down.",
  );
  await press.click();
  taken = await tool("take_ask", {});
  await write(stones[1], "Beats in a pattern.", taken.askId);
  await write(stones[2], "Music that swings.", taken.askId);
  await tool("finish_ask", { askId: taken.askId, outcome: "done" });
  await expect(stone("Jazz")).toContainText("Music that swings.");
  await expect(press).toHaveCount(0);
  await expect(agentPanel).toContainText(
    "Write the bridge to Jazz Claude Code wrote it.",
  );
  await picture(page, info, "written");
  expect(paid).toEqual([]);

  await request.delete(`/api/me/agent-tokens/${tokenId}`);
});
