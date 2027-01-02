import { expect, test, type Page } from "@playwright/test";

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
  // The server keeps the plan, so a browser that has never seen it can go on.
  await page.evaluate(() => sessionStorage.clear());
  await page.goto("/");
  await page
    .getByRole("button", { name: /Resume planned journey: Glass/ })
    .click();
  await expect(page.getByText("Journey written")).toBeVisible({
    timeout: 20000,
  });
  // A relationship that needs a Concept of its own waits for the reader.
  await page.getByRole("button", { name: "Leave out Common thread" }).click();
  await expect(page.getByText("Worth a Concept of its own?")).toHaveCount(0);
  await page.getByText("Progress by Concept").click();
  await expect(page.getByText("Origins · Written")).toBeVisible();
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

test("a topic the reader requires is missing until the plan has it", async ({
  page,
}) => {
  await page.goto("/");
  await page.getByLabel("What are you curious about?").fill("Glass");
  await page.getByRole("button", { name: /Plan a journey/ }).click();
  await page
    .getByLabel("What do you want this journey to help you understand?")
    .fill("Compare types of glass");
  const preview = page.getByRole("button", { name: "Preview plan" });
  await preview.click();
  const dialog = page.getByRole("dialog", { name: "Glass" });
  await expect(
    dialog.getByText(/nothing has checked that none is missing/),
  ).toBeVisible();
  await dialog.getByText("Edit settings").click();
  await page.getByLabel("Must include").fill("Origins\n\n Safety glass ");
  await preview.click();
  await expect(dialog.getByRole("alert")).toContainText(
    "Missing from the map: Safety glass",
  );
  await expect(dialog.getByText(/nothing has checked/)).toHaveCount(0);
  // Added by hand, it is covered.
  await dialog.getByRole("button", { name: "Edit topics" }).click();
  await dialog.getByLabel("New topic", { exact: true }).fill("Safety glass");
  await dialog.getByRole("button", { name: "Add topic" }).click();
  await expect(dialog.getByRole("alert")).toHaveCount(0);
  await expect(
    dialog.getByRole("button", { name: "Create and write journey" }),
  ).toBeEnabled();
});

test("a Concept written without its Source can be written again", async ({
  page,
}) => {
  await page.goto("/");
  await page.getByLabel("What are you curious about?").fill("Glass");
  await page.getByRole("button", { name: /Plan a journey/ }).click();
  await page
    .getByLabel("What do you want this journey to help you understand?")
    .fill("Compare types of glass");
  // As if Wikipedia had been slow for one Concept, until it is written again.
  let slow = true;
  await page.route(/\/plan(\/next)?$/, async (route) => {
    if (route.request().url().endsWith("/api/journeys/plan"))
      return route.continue();
    // The browser says that the app's own page asks, which is lost when the test asks for it.
    const headers = {
      ...route.request().headers(),
      "sec-fetch-site": "same-origin",
    };
    const response = await route.fetch({ headers });
    const progress = await response.json();
    for (const c of progress.concepts)
      if (slow && c.name === "Origins" && c.state === "Written")
        c.without = [{ sourceId: "wikipedia", use: "TooSlow" }];
    await route.fulfill({ response, json: progress });
  });
  await page.getByRole("button", { name: "Preview plan" }).click();
  await page.getByRole("button", { name: "Create and write journey" }).click();
  await expect(page.getByText("Journey written")).toBeVisible({
    timeout: 20000,
  });
  await expect(page.getByText("took too long to answer")).toBeVisible();
  slow = false;
  const refreshed = page.waitForResponse((r) => r.url().endsWith("/refresh"));
  await page.getByRole("button", { name: "Write Origins again" }).click();
  expect((await refreshed).ok()).toBeTruthy();
  await expect(page.getByText("took too long to answer")).toHaveCount(0);
});

test("edit the topics, raise a limit and compare groupings before approving", async ({
  page,
}) => {
  await page.goto("/");
  await page.getByLabel("What are you curious about?").fill("Glass");
  await page.getByRole("button", { name: /Plan a journey/ }).click();
  await page
    .getByLabel("What do you want this journey to help you understand?")
    .fill("Compare types of glass");
  await page.getByRole("slider", { name: "Children" }).press("Home");
  await page.getByRole("button", { name: "Preview plan" }).click();
  const dialog = page.getByRole("dialog", { name: "Glass" });
  await expect(dialog.getByRole("alert")).toContainText("Allow 2 children");
  let calls = 0;
  page.on("request", (request) => {
    if (request.url().endsWith("/api/journeys/plan")) calls++;
  });
  await dialog
    .getByRole("button", { name: "Use the limits this plan needs" })
    .click();
  await expect(dialog.getByRole("alert")).toHaveCount(0);

  await dialog.getByRole("button", { name: "Edit topics" }).click();
  await dialog.getByLabel("Name of Origins").fill("Early glass");
  await dialog.getByLabel("Name of Origins").press("Enter");
  await expect(dialog.getByLabel("Name of Early glass")).toBeEnabled();
  await dialog.getByRole("button", { name: "Remove Examples" }).click();
  await expect(dialog.getByLabel("Name of Examples")).toHaveCount(0);
  await dialog.getByLabel("New topic", { exact: true }).fill("Early glass");
  // The map can't hold a name twice.
  const add = dialog.getByRole("button", { name: "Add topic" });
  await expect(add).toBeDisabled();
  await dialog.getByLabel("New topic", { exact: true }).fill("Safety glass");
  await dialog
    .getByLabel("New topic goes under")
    .selectOption({ label: "Applications" });
  await add.click();
  await expect(dialog.getByLabel("Name of Safety glass")).toBeVisible();
  await dialog.getByLabel("Name of Safety glass").fill("Early glass");
  await dialog.getByLabel("Name of Safety glass").press("Enter");
  await expect(dialog.getByRole("alert")).toContainText("on the map twice");
  expect(calls).toBe(0);
});

test("the same topics are grouped another way, side by side", async ({
  page,
}) => {
  await page.goto("/");
  await page.getByLabel("What are you curious about?").fill("Glass");
  await page.getByRole("button", { name: /Plan a journey/ }).click();
  await page
    .getByLabel("What do you want this journey to help you understand?")
    .fill("Compare types of glass");
  await page.getByRole("button", { name: "Preview plan" }).click();
  const dialog = page.getByRole("dialog", { name: "Glass" });
  await dialog.getByText("Group the same topics another way").click();
  const again = page.waitForRequest((r) =>
    r.url().endsWith("/api/journeys/plan"),
  );
  await dialog.getByRole("button", { name: "Preview By time period" }).click();
  expect((await again).postDataJSON()).toMatchObject({
    grouping: "By time period",
    inventory: ["Origins", "Applications", "Examples"],
  });
  // What is removed after regrouping leaves the agreed coverage too, so the plan can still be approved.
  await dialog.getByRole("button", { name: "Edit topics" }).click();
  await dialog.getByRole("button", { name: "Remove Examples" }).click();
  await expect(dialog.getByLabel("Name of Examples")).toHaveCount(0);
  await expect(dialog.getByRole("alert")).toHaveCount(0);
  await expect(
    dialog.getByRole("button", { name: "Create and write journey" }),
  ).toBeEnabled();
  await dialog.getByRole("button", { name: "Done editing topics" }).click();
  const compare = dialog.getByRole("group", { name: "Groupings to compare" });
  await expect(
    compare.getByRole("button", { name: "By time period" }),
  ).toHaveAttribute("aria-pressed", "true");
  await compare.getByRole("button", { name: "By question" }).click();
  await expect(
    compare.getByRole("button", { name: "By question" }),
  ).toHaveAttribute("aria-pressed", "true");
});

test("thorough discovery keeps both previews and preserves required topics", async ({
  page,
}) => {
  await page.goto("/");
  await page.getByRole("button", { name: /Plan a journey/ }).click();
  await page.getByLabel("What are you curious about?").fill("Glass");
  await page
    .getByLabel("What do you want this journey to help you understand?")
    .fill("Compare uses");
  await page.getByLabel("Must include").fill("Origins");
  await page.getByLabel("Discovery effort").selectOption("thorough");
  const posts: { review?: string[]; mustInclude?: string[] }[] = [];
  page.on("request", (r) => {
    if (r.url().endsWith("/api/journeys/plan")) posts.push(r.postDataJSON());
  });
  await page.getByRole("button", { name: "Preview plan" }).click();
  const dialog = page.getByRole("dialog");
  await expect(
    dialog.getByRole("button", { name: "Reviewed" }),
  ).toHaveAttribute("aria-pressed", "true");
  expect(posts).toHaveLength(2);
  expect(posts[0].review).toBeUndefined();
  expect(posts[1].review).toContain("Origins");
  expect(posts[1].mustInclude).toEqual(["Origins"]);
  await dialog.getByText("What changed in review?").click();
  await expect(dialog.getByText("Only in original")).toBeVisible();
  await dialog.getByRole("button", { name: "Original" }).click();
  await expect(
    dialog.getByRole("button", { name: "Original" }),
  ).toHaveAttribute("aria-pressed", "true");
  await dialog.getByText("Edit settings").click();
  await page.route("**/api/journeys/plan", (route) =>
    route.request().postDataJSON().review
      ? route.fulfill({ status: 502, json: { message: "Test failure" } })
      : route.continue(),
  );
  await page.getByRole("button", { name: "Plan again" }).click();
  await expect(dialog.getByRole("alert")).toContainText(
    "Showing the original draft",
  );
  await expect(dialog.locator(".plan-stats")).toContainText("Unknown");
  await expect(
    dialog.getByRole("button", { name: "Create and write journey" }),
  ).toBeEnabled();
});

/** Previews a plan about the history of glass with these topics added, which the scripted model suggests dates for. */
async function previewHistory(page: Page, topics: string[]) {
  await page.goto("/");
  await page.getByLabel("What are you curious about?").fill("Glass");
  await page.getByRole("button", { name: /Plan a journey/ }).click();
  await page
    .getByLabel("What do you want this journey to help you understand?")
    .fill("Follow the history of glass");
  await page.getByRole("button", { name: "Preview plan" }).click();
  await addTopics(page, topics);
  return page.getByRole("dialog", { name: "Glass" });
}

async function addTopics(page: Page, topics: string[]) {
  const dialog = page.getByRole("dialog", { name: "Glass" });
  await dialog.getByRole("button", { name: "Edit topics" }).click();
  for (const topic of topics) {
    await dialog.getByLabel("New topic", { exact: true }).fill(topic);
    await dialog
      .getByLabel("New topic goes under")
      .selectOption({ label: "Applications" });
    await dialog.getByRole("button", { name: "Add topic" }).click();
    await expect(dialog.getByLabel(`Name of ${topic}`)).toBeVisible();
  }
  await dialog.getByRole("button", { name: "Done editing topics" }).click();
}

const datesBox = (page: Page) =>
  page.getByRole("checkbox", { name: /Find dates for the Timeline/ });

/** Approves the plan in the preview. Answers the journey's id. */
async function approve(page: Page): Promise<string> {
  const created = page.waitForResponse((r) =>
    r.url().endsWith("/api/journeys/planned"),
  );
  await page.getByRole("button", { name: "Create and write journey" }).click();
  return (await (await created).json()).id;
}

test("a planned journey gets its dates with no agent", async ({ page }) => {
  const dialog = await previewHistory(page, []);
  await expect(datesBox(page)).toBeChecked();
  await expect(dialog.getByText(/^Suggested, as this subject/)).toBeVisible();
  // What the reader chose stays when the topics change or are grouped another way.
  await datesBox(page).uncheck();
  await expect(dialog.getByText("Writing estimate")).toBeVisible();
  await dialog.getByText("Group the same topics another way").click();
  await dialog.getByRole("button", { name: "Preview By time period" }).click();
  await expect(
    dialog.getByRole("group", { name: "Groupings to compare" }),
  ).toBeVisible();
  await expect(datesBox(page)).not.toBeChecked();
  await dialog
    .getByRole("group", { name: "Groupings to compare" })
    .getByRole("button", { name: "By question" })
    .click();
  await addTopics(page, ["Early use", "Later use", "Undated use"]);
  await expect(datesBox(page)).not.toBeChecked();
  await datesBox(page).check();
  await expect(dialog.getByText("Estimate with dates")).toBeVisible();
  const id = await approve(page);
  await expect(
    page.getByText(
      "6 Events and 2 Eras are on the Timeline. 1 Concept has no dates.",
    ),
  ).toBeVisible({ timeout: 30000 });
  await expect(
    page.getByRole("heading", { name: "Journey written", exact: true }),
  ).toBeVisible();
  await page.getByRole("button", { name: "Open journey" }).click();
  await expect(page).toHaveURL(new RegExp(id));
  await page.getByRole("button", { name: "Timeline", exact: true }).click();
  const timeline = page.getByRole("region", { name: "Timeline" });
  await timeline.getByRole("button", { name: /^Origins begins/ }).click();
  await expect(timeline.locator(".event-more")).toContainText(/Dated by \S+\./);
  await expect(timeline.locator(".event-more")).not.toContainText("an agent");
});

test("the estimate counts the dates while they are wanted", async ({
  page,
}) => {
  // The scripted model has no price.
  await page.route("**/api/journeys/plan", async (route) => {
    const headers = {
      ...route.request().headers(),
      "sec-fetch-site": "same-origin",
    };
    const response = await route.fetch({ headers });
    const plan = {
      ...(await response.json()),
      price: { input: 2, output: 10 },
    };
    await route.fulfill({ response, json: plan });
  });
  const dialog = await previewHistory(page, []);
  await expect(dialog.getByText("Adds about $0.03.")).toBeVisible();
  await expect(dialog.getByText(/writing \$0.06, dates \$0.03/)).toBeVisible();
  await expect(dialog.getByText("Estimate with dates $0.09")).toBeVisible();
  await datesBox(page).uncheck();
  await expect(dialog.getByText("Writing estimate $0.06")).toBeVisible();
});

test("dates that can’t be read are tried again or left out", async ({
  page,
}) => {
  await previewHistory(page, ["Unreadable use"]);
  const id = await approve(page);
  await expect(
    page.getByText(/^5 Concepts couldn’t be read for dates/),
  ).toBeVisible({ timeout: 30000 });
  await expect(
    page.getByRole("heading", { name: "Journey written", exact: true }),
  ).toBeVisible();
  // Each goes alone now, so only the one that can't be read fails again.
  const steps: { retryDates: boolean }[] = [];
  page.on("request", (r) => {
    if (r.url().endsWith("/plan/next")) steps.push(r.postDataJSON());
  });
  await page.getByRole("button", { name: "Try dates again" }).click();
  await expect(
    page.getByText(
      "1 Concept couldn’t be read for dates, as the call to the model failed: Unreadable use.",
    ),
  ).toBeVisible({ timeout: 30000 });
  expect(steps.map((s) => s.retryDates)).toEqual([
    true,
    ...steps.slice(1).map(() => false),
  ]);
  // The offer outlives the dialog.
  await page.evaluate(() => sessionStorage.clear());
  await page.goto("/");
  await page
    .getByRole("button", {
      name: "Resume planned journey: Glass (finding dates)",
    })
    .first()
    .click();
  await page.getByRole("button", { name: "Leave undated" }).click();
  await expect(page.getByText("4 Events are on the Timeline.")).toBeVisible();
  await expect(
    page.getByRole("button", { name: "Try dates again" }),
  ).toHaveCount(0);
  const left = await (await page.request.get("/api/journeys/plans")).json();
  expect(left.map((p: { id: string }) => p.id)).not.toContain(id);
});

test("finding dates is paused, left out, wanted again and resumed", async ({
  page,
}) => {
  await previewHistory(page, ["Early use", "Later use"]);
  const hold = Promise.withResolvers<void>();
  const asked = Promise.withResolvers<void>();
  // The first step for dates waits until the reader has paused.
  await page.route("**/plan/next", async (route) => {
    const { linked } = await (
      await page.request.get(
        route
          .request()
          .url()
          .replace(/\/next$/, ""),
      )
    ).json();
    if (linked) {
      asked.resolve();
      await hold.promise;
    }
    await route.continue();
  });
  await approve(page);
  await asked.promise;
  await expect(
    page.getByRole("heading", { name: "Finding dates" }),
  ).toBeVisible();
  await expect(page.getByText(/Dates looked for in 0 of 6/)).toBeVisible();
  await page.getByRole("button", { name: "Pause", exact: true }).click();
  hold.resolve();
  // All six were read in that one call, and the Eras are left.
  const resume = page.getByRole("button", { name: "Resume", exact: true });
  await expect(resume).toBeVisible();
  await expect(page.getByText(/Dates looked for in 6 of 6/)).toBeVisible();
  await datesBox(page).uncheck();
  await expect(page.getByText("6 Events are on the Timeline.")).toBeVisible();
  await expect(resume).toHaveCount(0);
  await datesBox(page).check();
  await expect(resume).toBeVisible();
  await page.goto("/");
  await page
    .getByRole("button", {
      name: "Resume planned journey: Glass (finding dates)",
    })
    .first()
    .click();
  await expect(
    page.getByText("6 Events and 2 Eras are on the Timeline."),
  ).toBeVisible({ timeout: 30000 });
});

test("Eras that couldn’t be looked for are tried again on their own", async ({
  page,
}) => {
  await previewHistory(page, ["Early use", "Later use"]);
  // As if the last call had failed, until it is tried again.
  let failing = true;
  await page.route(/\/plan\/next$/, async (route) => {
    if (route.request().postDataJSON().retryDates) failing = false;
    const headers = {
      ...route.request().headers(),
      "sec-fetch-site": "same-origin",
    };
    const response = await route.fetch({ headers });
    const progress = await response.json();
    if (failing && progress.dates?.eras)
      Object.assign(progress.dates, {
        eras: 0,
        erasProblem: "Too slow",
        finished: false,
      });
    await route.fulfill({ response, json: progress });
  });
  await approve(page);
  await expect(
    page.getByRole("status").filter({
      hasText:
        "The Events are on the Timeline. Its Eras couldn’t be looked for.",
    }),
  ).toBeVisible({ timeout: 30000 });
  await page.getByRole("button", { name: "Try dates again" }).click();
  await expect(
    page.getByText("6 Events and 2 Eras are on the Timeline."),
  ).toBeVisible();
});
