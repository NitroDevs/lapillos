import { readFileSync } from "node:fs";
import { expect, request, type APIRequestContext } from "@playwright/test";
import { linksUrl } from "./ports";

// The second server in playwright.config.ts, which signs people in with links and sends its email to Mailpit, a mail
// server for tests that shows what it received through its api. In GitHub Actions Mailpit runs as a service container;
// locally, start it with
//   docker run --rm -p 1025:1025 -p 8025:8025 axllent/mailpit
// docs/sign-in-and-sharing.md, "Testing email with Mailpit", has more.

export const server = linksUrl;
export const mailpit = process.env.MAILPIT_URL ?? "http://localhost:8025";

// Each test sends to its own addresses, so that no test reads another's mail, and asks from its own visitor's address,
// as the tunnel would pass it on, so that the limit per client is each test's own.
const run = Date.now();
export const address = (name: string) => `${name}-${run}@example.test`;
let visitors = 0;
const visitor = () => `198.51.100.${++visitors}`;

/** A client of the Links server, as the web app is, with its own cookies. */
export const client = () =>
  request.newContext({
    baseURL: server,
    extraHTTPHeaders: {
      "X-Requested-With": "XMLHttpRequest",
      "CF-Connecting-IP": visitor(),
    },
  });

/** The one link to this server in the newest email to this address, waiting for it to arrive. */
export async function linkIn(to: string): Promise<string> {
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

export const token = (link: string) => link.split("#")[1];

/** Whether Mailpit is there. In GitHub Actions it always is, so a missing one fails rather than skips. */
export const mailpitUp = async () =>
  !!process.env.CI ||
  (await fetch(`${mailpit}/api/v1/messages`).then(
    (r) => r.ok,
    () => false,
  ));

// Parts of the tests side by side share a Mailpit.
const adminEmail = `admin-${new URL(server).port}@example.test`;

let signedIn: Promise<APIRequestContext> | null = null;

/**
 * The first admin, Ada, signed in: from the setup link in the server's log the first time, and by an emailed link once
 * that is used, as after a test fails and its worker starts again. Signed in once for all the specs a worker runs, as
 * an address may ask for only three links in 15 minutes. Not to be disposed.
 */
export const signInAdmin = () => (signedIn ??= signInAdminNow());

async function signInAdminNow(): Promise<APIRequestContext> {
  const admin = await client();
  const setup = readFileSync(process.env.LAPILLOS_E2E_LINKS_LOG ?? "", "utf8")
    .match(/\/setup#([A-Za-z0-9_-]{43})/g)
    ?.at(-1);
  const accepted = setup
    ? await admin.post("/api/invites/accept", {
        data: { token: setup.split("#")[1], name: "Ada", email: adminEmail },
      })
    : null;
  if (!accepted?.ok()) {
    // An earlier link, used already, would otherwise be read as the new one.
    const mail = await request.newContext({ baseURL: mailpit });
    await mail.delete("/api/v1/search", {
      params: { query: `to:"${adminEmail}"` },
    });
    await mail.dispose();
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
  return admin;
}
