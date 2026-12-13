import { readFileSync } from "node:fs";
import {
  expect,
  request,
  test,
  type APIRequestContext,
} from "@playwright/test";

// The invite and sign-in emails, end to end: the second server in playwright.config.ts signs people in with links and
// sends its email to Mailpit, a mail server for tests that shows what it received through its api. In GitHub Actions
// Mailpit runs as a service container; locally, start it with
//   docker run --rm -p 1025:1025 -p 8025:8025 axllent/mailpit
// docs/sign-in-and-sharing.md, "Testing email with Mailpit", has more.

const server = "http://localhost:5181";
const mailpit = process.env.MAILPIT_URL ?? "http://localhost:8025";

// Each test sends to its own addresses, so that no test reads another's mail, and asks from its own visitor's address,
// as the tunnel would pass it on, so that the limit per client is each test's own.
const run = Date.now();
const address = (name: string) => `${name}-${run}@example.test`;
let visitors = 0;
const visitor = () => `198.51.100.${++visitors}`;

/** A client of the Links server, as the web app is, with its own cookies. */
const client = () =>
  request.newContext({
    baseURL: server,
    extraHTTPHeaders: {
      "X-Requested-With": "XMLHttpRequest",
      "CF-Connecting-IP": visitor(),
    },
  });

/** The one link to this server in the newest email to this address, waiting for it to arrive. */
async function linkIn(to: string): Promise<string> {
  const mail = await request.newContext({ baseURL: mailpit });
  let link: string | undefined;
  await expect
    .poll(
      async () => {
        const found = await (
          await mail.get("/api/v1/search", { params: { query: `to:"${to}"` } })
        ).json();
        const newest = found.messages?.[0];
        if (!newest) return undefined;
        const message = await (
          await mail.get(`/api/v1/message/${newest.ID}`)
        ).json();
        link = (message.Text as string).match(
          new RegExp(`${server}/[a-z-]+#[A-Za-z0-9_-]{43}`),
        )?.[0];
        return link;
      },
      { message: `an email to ${to}`, timeout: 15_000 },
    )
    .toBeTruthy();
  await mail.dispose();
  return link!;
}

const token = (link: string) => link.split("#")[1];

let admin: APIRequestContext;
const adminEmail = "admin@example.test";

test.beforeAll(async () => {
  const up = await fetch(`${mailpit}/api/v1/messages`).then(
    (r) => r.ok,
    () => false,
  );
  // In GitHub Actions Mailpit is always there, so a missing one fails rather than skips.
  if (!process.env.CI) test.skip(!up, `Mailpit isn't running at ${mailpit}`);

  // The first admin, from the setup link in the server's log. A retry, after the link is used, signs in by email instead.
  admin = await client();
  const setup = readFileSync(process.env.LAPILLOS_E2E_LINKS_LOG ?? "", "utf8")
    .match(/\/setup#([A-Za-z0-9_-]{43})/g)
    ?.at(-1);
  const accepted = setup
    ? await admin.post("/api/invites/accept", {
        data: { token: setup.split("#")[1], name: "Ada", email: adminEmail },
      })
    : null;
  if (!accepted?.ok()) {
    expect(
      (
        await admin.post("/api/sign-in/email", { data: { email: adminEmail } })
      ).status(),
    ).toBe(202);
    expect(
      (
        await admin.post("/api/sign-in/link", {
          data: { token: token(await linkIn(adminEmail)) },
        })
      ).ok(),
    ).toBe(true);
  }
  expect((await (await admin.get("/api/me")).json()).role).toBe("admin");
});

test.afterAll(async () => admin?.dispose());

test("an emailed invite lets someone join from the link in it", async ({
  page,
}) => {
  const to = address("grace");
  const made = await (
    await admin.post("/api/admin/invites", {
      data: { role: "reader", email: to, send: true },
    })
  ).json();
  expect(made.sent).toBe(true);

  const link = await linkIn(to);
  // The email carries the same link the admin was shown.
  expect(link).toBe(made.link);
  await page.goto(link);
  await expect(
    page.getByText("Ada invited you to Lapillos as a reader."),
  ).toBeVisible();
  await page.getByLabel(/^Your name/).fill("Grace");
  await page.getByRole("button", { name: "Join", exact: true }).click();

  await expect(
    page.getByRole("heading", { name: "What are you curious about?" }),
  ).toBeVisible();
  const me = await (await page.request.get(`${server}/api/me`)).json();
  expect([me.name, me.email, me.role]).toEqual(["Grace", to, "reader"]);
});

test("someone asks for a sign-in link by email, and it signs them in once", async ({
  page,
}) => {
  const to = address("hedy");
  const made = await (
    await admin.post("/api/admin/invites", { data: { role: "reader" } })
  ).json();
  const joining = await client();
  expect(
    (
      await joining.post("/api/invites/accept", {
        data: { token: token(made.link), name: "Hedy", email: to },
      })
    ).ok(),
  ).toBe(true);
  await joining.dispose();

  // Asked for on the sign-in page, which answers the same for any address.
  await page.goto(server);
  await page.getByLabel("Email address").fill(to);
  await page
    .getByRole("button", { name: "Email me a sign-in link", exact: true })
    .click();
  await expect(page.getByRole("status")).toContainText(
    "a sign-in link is on its way",
  );
  const link = await linkIn(to);
  await page.goto(link);
  await expect(
    page.getByRole("heading", { name: "Sign in to Lapillos" }),
  ).toBeVisible();
  await page.getByRole("button", { name: "Sign in", exact: true }).click();

  await expect(
    page.getByRole("heading", { name: "What are you curious about?" }),
  ).toBeVisible();
  const me = await (await page.request.get(`${server}/api/me`)).json();
  // Using a link that was emailed to the address confirms it.
  expect([me.name, me.emailConfirmed]).toEqual(["Hedy", true]);

  // Used once, the link is refused, in the browser and through the api.
  const asking = await client();
  const again = await asking.post("/api/sign-in/link", {
    data: { token: token(link) },
  });
  expect([again.status(), (await again.json()).code]).toEqual([
    410,
    "linkUsed",
  ]);
  await asking.dispose();
});

test("an address nobody has is answered the same, and sent nothing", async () => {
  const someone = address("someone");
  const made = await (
    await admin.post("/api/admin/invites", { data: { role: "reader" } })
  ).json();
  const joining = await client();
  await joining.post("/api/invites/accept", {
    data: { token: token(made.link), name: "Someone", email: someone },
  });
  await joining.dispose();

  const nobody = address("nobody");
  const asking = await client();
  const answers = [
    await asking.post("/api/sign-in/email", { data: { email: nobody } }),
    await asking.post("/api/sign-in/email", { data: { email: someone } }),
  ];
  expect(answers.map((a) => a.status())).toEqual([202, 202]);
  expect(await answers[0].text()).toBe(await answers[1].text());
  await asking.dispose();

  // The server sends these one after another, so once the second has arrived, the first would have too.
  await linkIn(someone);
  const mail = await request.newContext({ baseURL: mailpit });
  const found = await (
    await mail.get("/api/v1/search", { params: { query: `to:"${nobody}"` } })
  ).json();
  expect(found.messages ?? []).toEqual([]);
  await mail.dispose();
});

test("an address may ask for three links in 15 minutes", async () => {
  const to = address("many");
  const statuses: number[] = [];
  for (let i = 0; i < 4; i++) {
    const asking = await client();
    const answer = await asking.post("/api/sign-in/email", {
      data: { email: to },
    });
    statuses.push(answer.status());
    if (answer.status() === 429) {
      expect((await answer.json()).code).toBe("tooManyEmails");
      expect(Number(answer.headers()["retry-after"])).toBeGreaterThan(0);
    }
    await asking.dispose();
  }
  expect(statuses).toEqual([202, 202, 202, 429]);
});
