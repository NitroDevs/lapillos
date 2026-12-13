import {
  expect,
  request,
  test,
  type APIRequestContext,
} from "@playwright/test";
import {
  address,
  client,
  linkIn,
  mailpit,
  mailpitUp,
  server,
  signInAdmin,
  token,
} from "./links-server";

// The invite and sign-in emails, end to end, through the Links server and Mailpit: see e2e/links-server.ts.

let admin: APIRequestContext;

test.beforeAll(async () => {
  test.skip(!(await mailpitUp()), `Mailpit isn't running at ${mailpit}`);
  admin = await signInAdmin();
});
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
