import { expect, test } from "@playwright/test";

test("stop planning and review on a phone without losing the setup", async ({
  page,
}) => {
  await page.setViewportSize({ width: 375, height: 667 });
  await page.goto("/");
  await page.getByRole("button", { name: /Plan a journey/ }).click();
  await page.getByLabel("What are you curious about?").fill("Glass");
  await page
    .getByLabel("What do you want this journey to help you understand?")
    .fill("Compare uses");
  const preview = page.getByRole("button", { name: "Preview plan" });
  const hold = Promise.withResolvers<void>();
  let calls = 0;
  page.on("request", (request) => {
    if (request.url().endsWith("/api/journeys/plan")) calls++;
  });
  await page.route(
    "**/api/journeys/plan",
    async (route) => {
      await hold.promise;
      await route.abort();
    },
    { times: 1 },
  );
  await preview.click();
  await expect(page.getByRole("progressbar")).toBeVisible();
  await page.getByRole("button", { name: "Stop planning" }).click();
  hold.resolve();
  await expect(preview).toBeVisible();
  expect(calls).toBe(1);
  await preview.click();
  const dialog = page.getByRole("dialog", { name: "Glass" });
  await expect(
    dialog.getByRole("button", { name: "Create and write journey" }),
  ).toBeInViewport();
  await expect(dialog.getByRole("heading", { name: "Glass" })).toBeInViewport();
  await expect(dialog.getByText("Edit settings")).toBeInViewport();
  await dialog.getByText("Edit settings").click();
  await page.getByRole("button", { name: "Return to preview" }).click();
  await expect(dialog).toBeVisible();
  expect(calls).toBe(2);
});

test("preview a grouping and change its limits without starting a journey", async ({
  page,
}) => {
  await page.goto("/");
  const concept = page.getByLabel("What are you curious about?");
  await concept.fill("Glass");
  await page.getByRole("button", { name: /Plan a journey/ }).click();
  const goal = page.getByLabel(
    "What do you want this journey to help you understand?",
  );
  await goal.fill("Compare types of glass");
  const dialog = page.getByRole("dialog", { name: "Glass" });
  const preview = page.getByRole("button", { name: "Preview plan" });
  await preview.click();
  await expect(dialog.getByRole("listitem")).toHaveCount(3);
  await expect(dialog.getByText(/Limitations and alternatives/)).toBeVisible();
  await expect(
    dialog.getByRole("button", { name: "Create and write journey" }),
  ).toBeInViewport();
  await dialog.getByText("Edit settings").click();
  await expect(page.getByText("Return to preview")).toBeVisible();
  await expect(page.getByRole("slider")).toHaveCount(4);
  const children = page.getByRole("slider", { name: "Children" });
  await children.press("Home");
  await expect(children).toHaveValue("1");
  await expect(page.getByText("Return to preview")).toHaveCount(0);
  await page.getByLabel("Approach").selectOption("Collection");
  await page.getByLabel("Group by").fill("By use");
  await preview.click();
  await expect(dialog.getByText(/By use/)).toBeVisible();
  await expect(dialog.getByText("Create and write journey")).toHaveCount(0);
  await expect(dialog.getByRole("alert")).toContainText("Allow 2 children");
  await page.keyboard.press("Escape");
  await expect(dialog).toHaveCount(0);
  await expect(concept).toHaveValue("Glass");
  await expect(goal).toHaveValue("Compare types of glass");
});

test("write the approved map, pause and resume from saved Concepts", async ({
  page,
}) => {
  await page.goto("/");
  await page.getByLabel("What are you curious about?").fill("glass");
  await page.getByRole("button", { name: /Give it a goal/ }).click();
  await page
    .getByLabel("What do you want this journey to help you understand?")
    .fill("Compare types of glass");
  await page.getByRole("button", { name: /Plan a journey/ }).click();
  await page.getByRole("button", { name: "Preview plan" }).click();
  await page.getByLabel("Section length").selectOption("long");
  const created = page.waitForResponse((r) =>
    r.url().endsWith("/api/journeys/planned"),
  );
  await page.getByRole("button", { name: "Create and write journey" }).click();
  const response = await created;
  expect(response.ok()).toBeTruthy();
  const { id } = await response.json();
  await page.getByRole("button", { name: "Pause", exact: true }).click();
  await expect(page.getByText("Writing paused")).toBeVisible();
  await page.reload();
  await page.getByRole("button", { name: /Resume planned journey/ }).click();
  await expect(page.getByText("Journey written")).toBeVisible({
    timeout: 20000,
  });
  await page.getByRole("button", { name: "Open journey" }).click();
  await expect(page).toHaveURL(new RegExp(id));
  const saved = await (await page.request.get(`/api/journeys/${id}`)).json();
  expect(saved.concepts).toHaveLength(4);
  expect(saved.concepts).toEqual(
    expect.arrayContaining(
      ["Glass", "Origins", "Applications", "Examples"].map((name) =>
        expect.objectContaining({
          name,
          status: "Reading",
          summary: expect.stringContaining(name),
        }),
      ),
    ),
  );
});
