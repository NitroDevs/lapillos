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

test("Explore goes to the reader's own agent, which writes it, and can be cancelled", async ({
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

  await page.goto(`/journeys/${journey.id}`);
  await page.getByRole("button", { name: "Whole map" }).click();
  await page.getByRole("checkbox", { name: "My agent" }).check();
  const panel = page.getByRole("region", { name: "Your agent" });
  const topic = page.locator(".face.topic", { hasText: "Sea urchin" });

  // Pressed, it waits for the agent, and the map stays.
  await topic.click();
  await expect(panel).toContainText("Sea urchin Waiting for your agent…");
  await expect(topic).toContainText("Waiting for your agent…");
  await expect(page.locator(".card")).toHaveCount(0);
  await picture(page, info, "waiting");

  await panel.getByRole("button", { name: "Cancel" }).click();
  await expect(panel).toContainText("Sea urchin Cancelled.");
  await expect(topic).toContainText("What eats kelp");

  // Asked again, the agent takes it and writes it.
  await topic.click();
  await expect(panel).toContainText("Waiting for your agent…");
  const taken = await callTool(request, token, "take_ask", {});
  await expect(panel).toContainText("Sea urchin Claude Code is writing…");
  await callTool(request, token, "report_ask", {
    askId: taken.askId,
    done: 1,
    of: 2,
    note: "Reading about grazing",
  });
  await expect(panel).toContainText("1 of 2. Reading about grazing");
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
  await panel.getByRole("button", { name: "Open" }).click();
  await expect(page.locator(".card")).toContainText(
    "Urchins graze on kelp holdfasts.",
  );
  await picture(page, info, "open");

  await request.delete(`/api/me/agent-tokens/${tokenId}`);
});
