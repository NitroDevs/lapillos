import { expect, type APIRequestContext } from "@playwright/test";

/** Calls one of the MCP server's tools with an agent token, answering the text of its result as JSON. */
export async function callTool(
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
