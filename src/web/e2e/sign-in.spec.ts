import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Page } from "@playwright/test";

// The server for these tests runs with no sign-in, so the first test uses it as it is. The others answer the sign-in
// requests here, to show the pages for the other modes and for a reader; the server's own tests cover what it does.

const menu = (page: Page) => page.getByRole("list", { name: "Menu" });

const reader = {
  id: "p2",
  name: "Grace",
  email: "grace@example.test",
  emailConfirmed: true,
  role: "reader",
};

/** Answers GET /api/sign-in with this, as a server in another mode would. */
const signInAs = (page: Page, status: object) =>
  page.route("**/api/sign-in", (route) =>
    route.fulfill({
      json: { emailLinks: false, accessEmail: null, ...status },
    }),
  );

test("with no sign-in, the owner names themself under You", async ({
  page,
}) => {
  await page.goto("/");
  const before = (await (await page.request.get("/api/me")).json()).name;
  await page.getByRole("button", { name: "Menu" }).click();
  await expect(menu(page).getByRole("link")).toHaveText([
    "New journey",
    "You",
    "Overview",
    "Costs",
    "Settings",
    "AI models",
    "Database backup",
    /what.s new|Releases/,
  ]);

  await menu(page).getByRole("link", { name: "You" }).click();
  await expect(page).toHaveURL("/you");
  await expect(page.getByRole("heading", { level: 1 })).toBeFocused();
  const you = page.getByRole("main");
  await expect(you).toContainText("Admin");
  // No sessions with no sign-in: everyone is the owner.
  await expect(
    you.getByRole("heading", { name: "Where you're signed in" }),
  ).toHaveCount(0);
  await you.getByRole("textbox", { name: "Your name" }).fill("Ada Tester");
  await you.getByRole("button", { name: "Save" }).click();
  await expect(you).toContainText("Saved.");
  expect((await (await page.request.get("/api/me")).json()).name).toBe(
    "Ada Tester",
  );
  await page.screenshot({ path: test.info().outputPath("you.png") });

  // Put back, as the other tests share the owner.
  await page.request.put("/api/me", { data: { name: before || "Reader" } });
});

test("a reader is offered no admin choices", async ({ page }) => {
  await signInAs(page, { mode: "links", person: reader });
  await page.goto("/");
  await expect(
    page.getByRole("heading", { name: "What are you curious about?" }),
  ).toBeVisible();
  await expect(page.getByRole("button", { name: "Change model" })).toHaveCount(
    0,
  );
  await page.getByRole("button", { name: "Menu" }).click();
  const offered = [
    "New journey",
    "You",
    "Overview",
    "Costs",
    /what.s new|Releases/,
  ];
  await expect(menu(page).getByRole("link")).toHaveText(offered);
  await expect(menu(page).getByRole("button")).toHaveText(["Sign out"]);

  await page.goto("/journeys");
  await page.getByRole("button", { name: "Menu" }).click();
  await expect(menu(page).getByRole("link")).toHaveText(offered);

  // An admin's address says so, and asks the server for nothing.
  await page.goto("/people");
  await expect(page.getByRole("main")).toContainText(
    "Only an admin can open this.",
  );
});

test("signed out, the app says how to get in", async ({ page }) => {
  await signInAs(page, { mode: "links", person: null });
  await page.goto("/journeys");
  await expect(
    page.getByRole("heading", { name: "Sign in to Lapillos" }),
  ).toBeVisible();
  await expect(
    page.getByText("Ask its admin for a sign-in link"),
  ).toBeVisible();
});

const pasting = (page: Page) => page.getByLabel(/^Paste a link/);

test("only the installed app takes a pasted link", async ({ page }) => {
  await signInAs(page, { mode: "links", person: null, emailLinks: true });
  await page.goto("/");
  await expect(
    page.getByRole("button", { name: "Email me a sign-in link" }),
  ).toBeVisible();
  await expect(pasting(page)).toHaveCount(0);
});

test.describe("installed on an iPhone", () => {
  test.beforeEach(async ({ page }) => {
    // As Safari says of a page opened from the home screen.
    await page.addInitScript(() =>
      Object.defineProperty(navigator, "standalone", { value: true }),
    );
  });

  test("a pasted sign-in link signs in, after what is wrong with others is said", async ({
    page,
    baseURL,
  }) => {
    let person: typeof reader | null = null;
    const asked: string[] = [];
    await page.route("**/api/sign-in", (route) =>
      route.fulfill({
        json: { mode: "links", emailLinks: true, accessEmail: null, person },
      }),
    );
    await page.route("**/api/sign-in/link", (route) => {
      const { token } = route.request().postDataJSON();
      asked.push(token);
      if (token === "used")
        return route.fulfill({
          status: 410,
          json: { code: "linkUsed", message: "This link was used already." },
        });
      person = reader;
      return route.fulfill({ json: {} });
    });
    await page.goto("/");
    const use = page.getByRole("button", { name: "Use this link" });
    // Until the app has drawn it, there is nothing to check.
    await expect(use).toBeVisible();
    const { violations } = await new AxeBuilder({ page }).analyze();
    expect(violations).toEqual([]);

    for (const wrong of [
      "https://evil.example/sign-in#abc",
      `${baseURL}/sign-in`,
      `${baseURL}/journeys#abc`,
    ]) {
      await pasting(page).fill(wrong);
      await use.click();
      await expect(page.getByRole("alert")).toContainText("whole link");
    }
    expect(asked).toEqual([]);

    await pasting(page).fill(`${baseURL}/sign-in#used`);
    await use.click();
    await expect(page.getByRole("alert")).toHaveText(
      "This link was used already.",
    );

    await pasting(page).fill(` ${baseURL}/sign-in#good `);
    await use.click();
    await expect(
      page.getByRole("heading", { name: "What are you curious about?" }),
    ).toBeVisible();
    expect(asked).toEqual(["used", "good"]);
  });

  test("a pasted invite opens", async ({ page, baseURL }) => {
    await signInAs(page, { mode: "links", person: null });
    await page.route("**/api/invites/look", (route) =>
      route.fulfill({
        json: {
          setup: false,
          role: "reader",
          invitedBy: "Ada",
          email: null,
          expiresAt: null,
        },
      }),
    );
    await page.goto("/");
    await pasting(page).fill(`${baseURL}/invite#abc`);
    await page.getByRole("button", { name: "Use this link" }).click();
    await expect(
      page.getByText("Ada invited you to Lapillos as a reader."),
    ).toBeVisible();
    // The installed app has no Back of its own.
    await page.getByRole("button", { name: "Back to sign in" }).click();
    await expect(pasting(page)).toBeVisible();
  });
});

test("a public page isn't the app, so the home screen keeps its own address", async ({
  page,
}) => {
  await page.goto(`/p/${"a".repeat(43)}`);
  await expect(page.locator("#root > *").first()).toBeAttached();
  await expect(page.locator('link[rel="manifest"]')).toHaveCount(0);
  await expect(page.locator('link[rel="apple-touch-icon"]')).toHaveCount(1);
});

test("the app can be installed: its manifest and icons load", async ({
  page,
}) => {
  await page.goto("/");
  const cdp = await page.context().newCDPSession(page);
  const { url, errors, data } = await cdp.send("Page.getAppManifest");
  expect([new URL(url).pathname, errors]).toEqual([
    "/manifest.webmanifest",
    [],
  ]);
  const { display, icons } = JSON.parse(data!);
  expect(display).toBe("standalone");
  const touch = await page
    .locator('link[rel="apple-touch-icon"]')
    .getAttribute("href");
  const sizes = await page.evaluate(
    (all) =>
      Promise.all(
        all.map(async (src) => {
          const image = new Image();
          image.src = src;
          await image.decode();
          return `${src} ${image.naturalWidth}x${image.naturalHeight}`;
        }),
      ),
    [touch!, ...icons.map((i: { src: string }) => i.src)],
  );
  expect(sizes).toEqual([
    "/icons/180.png 180x180",
    ...icons.map((i: { src: string; sizes: string }) => `${i.src} ${i.sizes}`),
  ]);
});

const publicJourney = (n: number) => ({
  link: `/p/${String(n).padStart(43, "a")}`,
  name: `Basalt ${n}`,
  summary: "A dark rock from lava that cooled fast.",
  subject: n % 2 ? "EarthAndSpace" : null,
  goal: n === 1 ? "Tell one lava rock from another" : null,
  startedAt: "2026-12-01T09:00:00Z",
  updatedAt: "2026-12-20T09:00:00Z",
  topics: n,
  connections: n - 1,
  crossLinks: n === 3 ? 1 : 0,
});

/** Answers the Public list with this many journeys, a page at a time. */
const listPublicly = (page: Page, total: number) =>
  page.route("**/api/public/journeys?*", (route) => {
    const skip = Number(
      new URL(route.request().url()).searchParams.get("skip"),
    );
    return route.fulfill({
      json: {
        total,
        journeys: Array.from({ length: total }, (_, i) => publicJourney(i + 1))
          // One was changed since the page before, so the last of that page comes again.
          .slice(Math.max(skip - 1, 0), skip + 24),
      },
    });
  });

for (const [on, width] of [
  ["a desktop", 1280],
  ["a phone", 375],
] as const)
  test(`signed out on ${on}, the public journeys come after the sign-in`, async ({
    page,
  }) => {
    await page.setViewportSize({ width, height: 760 });
    await signInAs(page, { mode: "links", person: null, emailLinks: true });
    await listPublicly(page, 30);
    await page.goto("/");
    const list = page.getByRole("region", { name: "Public journeys" });
    await expect(list.getByRole("link")).toHaveCount(24);
    await expect(list.getByRole("link").first()).toContainText(
      /Basalt 1.*Tell one lava rock from another.*1 topic/,
    );
    await expect(
      page.getByRole("button", { name: "Email me a sign-in link" }),
    ).toBeInViewport();
    await page.screenshot({ path: test.info().outputPath("public-list.png") });
    expect(
      await page.evaluate(
        () =>
          document.querySelector("main")!.scrollWidth -
          document.querySelector("main")!.clientWidth,
      ),
    ).toBeLessThanOrEqual(0);
    const { violations } = await new AxeBuilder({ page })
      .withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa"])
      .analyze();
    expect(violations.map((v) => v.id)).toEqual([]);

    await list.getByRole("button", { name: "Show more" }).click();
    await expect(list.getByRole("link")).toHaveCount(30);
    // The button has gone, and the first of the new ones has the focus.
    await expect(list.getByRole("button", { name: "Show more" })).toHaveCount(
      0,
    );
    await expect(list.getByRole("link").nth(24)).toBeFocused();
  });

test("with nothing listed, or no list to be had, signing in goes on without it", async ({
  page,
}) => {
  await signInAs(page, { mode: "links", person: null });
  await listPublicly(page, 0);
  const asked = page.waitForResponse("**/api/public/journeys?*");
  await page.goto("/");
  await asked;
  const signIn = page.getByRole("heading", { name: "Sign in to Lapillos" });
  // It waits for the answer, so by now the list would be there.
  await expect(signIn).toBeVisible();
  await expect(page.getByText("Public journeys")).toHaveCount(0);

  await page.route("**/api/public/journeys?*", (route) =>
    route.fulfill({
      status: 429,
      json: { code: "publicLimit", message: "Wait a moment." },
    }),
  );
  const refused = page.waitForResponse("**/api/public/journeys?*");
  await page.reload();
  await refused;
  await expect(signIn).toBeVisible();
  await expect(page.getByText("Wait a moment.")).toHaveCount(0);
  // The list's own page says why.
  await page.goto("/p");
  await expect(page.getByRole("alert")).toHaveText("Wait a moment.");
  await listPublicly(page, 1);
  await page.getByRole("button", { name: "Try again" }).click();
  await expect(page.getByRole("link", { name: /Basalt 1/ })).toBeVisible();
});

test("a slow list doesn't keep anyone from signing in", async ({ page }) => {
  await signInAs(page, { mode: "links", person: null });
  let answer = () => {};
  const held = new Promise<void>((done) => (answer = done));
  await page.route("**/api/public/journeys?*", async (route) => {
    await held;
    await route.fulfill({ json: { total: 1, journeys: [publicJourney(1)] } });
  });
  await page.goto("/");
  await expect(
    page.getByRole("heading", { name: "Sign in to Lapillos" }),
  ).toBeVisible();
  await expect(page.getByText("Public journeys")).toHaveCount(0);
  answer();
  await expect(page.getByRole("link", { name: /Basalt 1/ })).toBeVisible();
});

test("showing more misses none when one leaves the list, and keeps the focus when refused", async ({
  page,
}) => {
  let journeys = Array.from({ length: 26 }, (_, i) => publicJourney(i + 1));
  let refuse = false;
  await page.route("**/api/public/journeys?*", (route) => {
    const skip = Number(
      new URL(route.request().url()).searchParams.get("skip"),
    );
    return refuse
      ? route.fulfill({
          status: 429,
          json: { code: "publicLimit", message: "Wait a moment." },
        })
      : route.fulfill({
          json: {
            total: journeys.length,
            journeys: journeys.slice(skip, skip + 24),
          },
        });
  });
  await page.goto("/p");
  const more = page.getByRole("button", { name: "Show more" });
  await expect(more).toBeVisible();

  refuse = true;
  await more.focus();
  await page.keyboard.press("Enter");
  await expect(page.getByRole("alert")).toHaveText("Wait a moment.");
  await expect(more).toBeFocused();

  // The first is taken off, so the 25th is where the 24th was.
  refuse = false;
  journeys = journeys.slice(1);
  await page.keyboard.press("Enter");
  const next = page.getByRole("link", { name: /Basalt 25/ });
  await expect(next).toBeFocused();
  await expect(page.getByRole("link", { name: /Basalt 26/ })).toBeVisible();
  await expect(more).toHaveCount(0);
});

test("let in by Access but not invited, the app says who isn't", async ({
  page,
}) => {
  await signInAs(page, {
    mode: "access",
    person: null,
    accessEmail: "stranger@example.test",
  });
  await page.goto("/");
  await expect(
    page.getByRole("heading", { name: "You haven't been invited yet" }),
  ).toBeVisible();
  await expect(page.getByText("stranger@example.test")).toBeVisible();
});

test("an invite says what it is, and does nothing until accepted", async ({
  page,
}) => {
  let joined = false;
  const accepted: unknown[] = [];
  await page.route("**/api/sign-in", (route) =>
    route.fulfill({
      json: {
        mode: "links",
        emailLinks: false,
        accessEmail: null,
        person: joined ? reader : null,
      },
    }),
  );
  await page.route("**/api/invites/look", (route) =>
    route.fulfill({
      json: {
        setup: false,
        role: "reader",
        invitedBy: "Ada",
        note: null,
        expiresAt: "2026-12-20T12:00:00Z",
        email: null,
      },
    }),
  );
  await page.route("**/api/invites/accept", async (route) => {
    accepted.push(route.request().postDataJSON());
    joined = true;
    await route.fulfill({ json: reader });
  });

  await page.goto("/invite#a-token-from-the-link");
  await expect(
    page.getByRole("heading", { name: "Join Lapillos" }),
  ).toBeVisible();
  await expect(
    page.getByText("Ada invited you to Lapillos as a reader."),
  ).toBeVisible();
  expect(accepted).toEqual([]);
  await page.screenshot({ path: test.info().outputPath("invite.png") });

  await page.getByLabel(/^Your name/).fill("Grace");
  await page.getByRole("button", { name: "Join", exact: true }).click();

  await expect(
    page.getByRole("heading", { name: "What are you curious about?" }),
  ).toBeVisible();
  await expect(page).toHaveURL("/");
  expect(accepted).toEqual([{ token: "a-token-from-the-link", name: "Grace" }]);
});

test("a used link says so", async ({ page }) => {
  await page.route("**/api/invites/look", (route) =>
    route.fulfill({
      status: 410,
      json: { code: "linkUsed", message: "This link has been used." },
    }),
  );
  await page.goto("/setup#an-old-token");
  await expect(
    page.getByRole("heading", { name: "This link doesn't work" }),
  ).toBeVisible();
  await expect(page.getByRole("alert")).toHaveText("This link has been used.");
});

test("with sign-in on, choices about a held database need the code from the log", async ({
  page,
}) => {
  const held = {
    state: "held",
    file: "lapillos.db",
    version: 0,
    supportedVersion: 11,
    problem: "unstamped",
    message: null,
    size: 4096,
    modifiedAt: "2026-12-13T04:52:54Z",
    replaced: null,
    codeRequired: true,
  };
  const asked: unknown[] = [];
  await page.route("**/api/database", (route) => route.fulfill({ json: held }));
  await page.route("**/api/database/rename", async (route) => {
    asked.push(route.request().postDataJSON());
    await route.fulfill({
      json: {
        ...held,
        state: "ready",
        replaced: {
          action: "renamed",
          renamedTo: "lapillos-v0.db",
          at: "",
          atStartup: false,
        },
      },
    });
  });

  await page.goto("/");
  const code = page.getByRole("textbox", {
    name: /^Code from the server's log/,
  });
  await code.fill("ABCD EFGH JKLM");
  await expect(page.getByRole("link", { name: "Download" })).toHaveAttribute(
    "href",
    "/api/database/copy?code=ABCD%20EFGH%20JKLM",
  );
  await page.getByRole("button", { name: "Keep it" }).click();

  await expect(
    page.getByRole("heading", { name: "Lapillos has a new database" }),
  ).toBeVisible();
  expect(asked).toEqual([{ confirm: "lapillos.db", code: "ABCD EFGH JKLM" }]);
});

const admin = {
  id: "p1",
  name: "Ada",
  email: "ada@example.test",
  emailConfirmed: true,
  role: "admin",
};
const listed = (person: typeof admin, more: object = {}) => ({
  ...person,
  createdAt: "2026-12-13T08:00:00Z",
  lastSeenAt: "2026-12-13T09:00:00Z",
  sessions: 1,
  journeys: 2,
  removed: false,
  removedAt: null,
  costThisMonth: {
    cost: 0,
    inputTokens: 0,
    outputTokens: 0,
    calls: 0,
    unpriced: 0,
  },
  ...more,
});

test("an admin invites someone, and copies the link shown that once", async ({
  page,
}) => {
  const made: unknown[] = [];
  const revoked: string[] = [];
  const invite = {
    id: "i1",
    role: "reader",
    note: "Mum",
    email: null,
    state: "open",
    createdBy: { id: "p1", name: "Ada" },
    createdAt: "2026-12-13T09:00:00Z",
    expiresAt: "2026-12-20T09:00:00Z",
    usedBy: null,
    usedAt: null,
  };
  let invites: object[] = [];
  await signInAs(page, { mode: "links", person: admin });
  await page.route("**/api/admin/people", (route) =>
    route.fulfill({ json: [listed(admin)] }),
  );
  await page.route("**/api/admin/invites", async (route) => {
    if (route.request().method() === "POST") {
      made.push(route.request().postDataJSON());
      invites = [invite];
      await route.fulfill({
        json: {
          invite,
          link: "http://localhost/invite#new-token",
          sent: false,
        },
      });
    } else await route.fulfill({ json: invites });
  });
  await page.route("**/api/admin/invites/i1", async (route) => {
    revoked.push(route.request().method());
    invites = [{ ...invite, state: "revoked" }];
    await route.fulfill({ status: 204 });
  });

  await page.goto("/");
  await page.getByRole("button", { name: "Menu" }).click();
  await menu(page).getByRole("link", { name: "People" }).click();
  await expect(page).toHaveURL("/people");
  const people = page.getByRole("main");

  // The only admin can't stop being one, or be removed: Lapillos needs an admin.
  await expect(
    people.getByRole("combobox", { name: "Ada's role" }),
  ).toBeDisabled();
  await people.getByRole("button", { name: "More for Ada" }).click();
  await expect(people.getByRole("button", { name: "Remove…" })).toBeDisabled();
  await page.keyboard.press("Escape");
  await expect(people).toContainText("You're the only admin.");

  await people.getByRole("button", { name: "Invite someone…" }).click();
  await people.getByLabel("Note").fill("Mum");
  await people.getByRole("button", { name: "Make an invite link" }).click();
  await expect(people.getByRole("textbox", { name: "Link" })).toHaveValue(
    "http://localhost/invite#new-token",
  );
  await expect(people).toContainText("Send this link to Mum");
  expect(made).toEqual([{ role: "reader", note: "Mum", days: 7 }]);
  await page.screenshot({ path: test.info().outputPath("people.png") });

  await people.getByRole("button", { name: "Revoke" }).click();
  await expect(people.getByText(/revoked/)).toBeVisible();
  expect(revoked).toEqual(["DELETE"]);
});

test("with no sign-in there's nobody to invite, so no People", async ({
  page,
}) => {
  await page.goto("/");
  await page.getByRole("button", { name: "Menu" }).click();
  await expect(menu(page).getByRole("link", { name: "You" })).toBeVisible();
  await expect(menu(page).getByRole("link", { name: "People" })).toHaveCount(0);
  await page.goto("/people");
  await expect(page.getByRole("main")).toContainText(
    "This Lapillos has no sign-in, so there is nobody to invite.",
  );
});

test("a copied sign-in link signs in only when its button is pressed", async ({
  page,
}) => {
  let signedIn = false;
  const used: unknown[] = [];
  await page.route("**/api/sign-in", (route) =>
    route.fulfill({
      json: {
        mode: "links",
        emailLinks: false,
        accessEmail: null,
        person: signedIn ? reader : null,
      },
    }),
  );
  await page.route("**/api/sign-in/link", async (route) => {
    used.push(route.request().postDataJSON());
    signedIn = true;
    await route.fulfill({ json: reader });
  });

  await page.goto("/sign-in#a-sign-in-token");
  await expect(
    page.getByRole("heading", { name: "Sign in to Lapillos" }),
  ).toBeVisible();
  expect(used).toEqual([]);
  await page.getByRole("button", { name: "Sign in" }).click();
  await expect(
    page.getByRole("heading", { name: "What are you curious about?" }),
  ).toBeVisible();
  await expect(page).toHaveURL("/");
  expect(used).toEqual([{ token: "a-sign-in-token" }]);
});

const cost = (dollars: number, calls = 1) => ({
  cost: dollars,
  inputTokens: 1000 * calls,
  outputTokens: 500 * calls,
  calls,
  unpriced: 0,
});

test("a reader's Costs shows only what they asked for", async ({ page }) => {
  await signInAs(page, { mode: "links", person: reader });
  await page.route("**/api/me/costs", (route) =>
    route.fulfill({ json: { total: cost(1.5, 30), thisMonth: cost(0.25, 5) } }),
  );
  await page.goto("/");
  await page.getByRole("button", { name: "Menu" }).click();
  await menu(page).getByRole("link", { name: "Costs" }).click();
  await expect(page).toHaveURL("/costs");
  const costs = page.getByRole("main");
  await expect(
    costs.getByRole("heading", { name: "What you asked for" }),
  ).toBeVisible();
  await expect(costs).toContainText("$0.2500");
  await expect(costs).toContainText("$1.50");
  await expect(
    costs.getByRole("heading", { name: "Every journey" }),
  ).toHaveCount(0);
});

test("an admin's Costs shows each Person's share", async ({ page }) => {
  await signInAs(page, { mode: "links", person: { ...reader, role: "admin" } });
  await page.route("**/api/me/costs", (route) =>
    route.fulfill({ json: { total: cost(2, 40), thisMonth: cost(1, 20) } }),
  );
  await page.route("**/api/admin/costs", (route) =>
    route.fulfill({
      json: {
        total: cost(3, 60),
        thisMonth: cost(1.25, 25),
        today: cost(0.42, 8),
        dailyCap: {
          amount: 5,
          perPerson: null,
          reached: false,
          resetsAt: "2099-01-01T00:00:00Z",
        },
        models: [],
        people: [
          {
            id: "p2",
            name: "Grace",
            removed: false,
            total: cost(2, 40),
            thisMonth: cost(1, 20),
            today: cost(0.42, 8),
          },
          {
            id: "p3",
            name: "Alan",
            removed: true,
            total: cost(1, 20),
            thisMonth: cost(0.25, 5),
            today: cost(0, 0),
          },
        ],
      },
    }),
  );
  await page.goto("/");
  await page.getByRole("button", { name: "Menu" }).click();
  await menu(page).getByRole("link", { name: "Costs" }).click();
  await expect(page).toHaveURL("/costs");
  const costs = page.getByRole("main");
  const people = costs.getByRole("table", { name: "By person" });
  await expect(people.getByRole("row")).toHaveText([
    /Today\s*This month\s*In all/,
    /Grace\s*\$0\.4200\s*\$1\.00\s*\$2\.00/,
    /Alan \(removed\)\s*\$0\s*\$0\.2500\s*\$1\.00/,
  ]);
  await expect(costs).toContainText("$0.4200 of $5.00");
  await expect(
    costs.getByRole("heading", { name: "What you asked for" }),
  ).toBeVisible();
  await page.screenshot({ path: test.info().outputPath("costs.png") });
});

test("a reader who has reached their daily cap is told so before asking, and in Costs", async ({
  page,
}) => {
  const midnight = new Date();
  midnight.setUTCHours(24, 0, 0, 0);
  const said =
    /^You've reached your daily cap for AI writing\. You can write again at \d/;
  await page.goto("/");
  await page.getByLabel("What are you curious about?").fill("Basalt");
  await page.getByRole("button", { name: "Explore", exact: true }).click();
  const card = page.locator('article.card[aria-hidden="false"]');
  await expect(card.getByRole("status")).toHaveText("Reading");
  await expect(card.getByText(said)).toHaveCount(0);

  // Another tab has used it up since: the first question says so, and so does everything after.
  await page.route("**/api/journeys/*/concepts/*/tellMeMore", (route) =>
    route.fulfill({
      status: 429,
      headers: { "Retry-After": "3600" },
      json: { code: "personDailyCap", message: "After midnight UTC." },
    }),
  );
  await card.getByRole("button", { name: "Tell me more" }).click();
  await expect(card.getByRole("alert")).toContainText(
    "You've reached your daily cap for AI writing.",
  );
  await expect(card.getByRole("alert")).not.toContainText("UTC");
  await expect(card.getByRole("button", { name: "Try again" })).toHaveCount(0);

  // Opened again, the server says so before anything is asked.
  await page.route("**/api/me/costs", (route) =>
    route.fulfill({
      json: {
        total: cost(3, 60),
        thisMonth: cost(2, 40),
        today: cost(1.02, 20),
        dailyCap: {
          amount: 1,
          reached: "personDailyCap",
          resetsAt: midnight.toISOString(),
        },
      },
    }),
  );
  await page.reload();
  await expect(card.getByText(said)).toBeVisible();
  await page.getByRole("button", { name: "Menu" }).click();
  await menu(page).getByRole("link", { name: "Costs" }).click();
  await expect(page).toHaveURL("/costs");
  const costs = page.getByRole("main");
  await expect(costs.getByText(said)).toBeVisible();
  await expect(costs).toContainText("$1.02 of $1.00");
});

test("what is said of a daily cap goes once writing starts again", async ({
  page,
}) => {
  await page.clock.install();
  let capped = false;
  await page.route("**/api/journeys/*/concepts/*/tellMeMore", (route) =>
    capped
      ? route.fulfill({
          status: 429,
          headers: { "Retry-After": "3600" },
          json: { code: "personDailyCap", message: "After midnight UTC." },
        })
      : route.fulfill({ status: 500 }),
  );
  await page.goto("/");
  await page.getByLabel("What are you curious about?").fill("Basalt");
  await page.getByRole("button", { name: "Explore", exact: true }).click();
  const card = page.locator('article.card[aria-hidden="false"]');
  await expect(card.getByRole("status")).toHaveText("Reading");
  const more = card.getByRole("button", { name: "Tell me more" });
  await more.click();
  await expect(card.getByRole("alert")).toBeVisible();
  await expect(card.getByRole("alert")).not.toContainText("daily cap");

  capped = true;
  await more.click();
  await expect(card.getByRole("alert")).toContainText(
    "You've reached your daily cap for AI writing.",
  );
  await page.clock.fastForward("02:00:00");
  await expect(card.getByRole("alert")).toContainText(
    "You can write again now.",
  );
});

test("writing turned away says whose limit it reached", async ({ page }) => {
  await page.route("**/api/journeys", (route) =>
    route.request().method() === "POST"
      ? route.fulfill({
          status: 429,
          json: {
            code: "personLimit",
            message:
              "You have reached your own limit on writing for now. Try again soon.",
          },
        })
      : route.fallback(),
  );
  await page.goto("/");
  await page.getByLabel("What are you curious about?").fill("Basalt");
  await page.getByRole("button", { name: "Explore", exact: true }).click();
  await expect(
    page.getByText(
      "You have reached your own limit on writing for now. Try again soon.",
    ),
  ).toBeVisible();
});
