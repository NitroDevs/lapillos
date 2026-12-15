import { expect, test, type Page } from "@playwright/test";

// Lapillos as an MCP server: agent tokens are made in You, shown once, and work against /mcp.

const unique = () => `x${Date.now().toString(36)}`;

async function openYou(page: Page) {
  await page.goto("/");
  await page.locator(".masthead").getByRole("button", { name: "Menu" }).click();
  await page.getByRole("button", { name: "You", exact: true }).click();
  return page.getByRole("dialog", { name: "You" });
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
    `claude mcp add --transport http lapillos http://localhost:5183/mcp --header "Authorization: Bearer ${token}"`,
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

  await row.getByRole("button", { name: "Revoke" }).click();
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
