import {
  expect,
  test,
  type APIRequestContext,
  type Page,
} from "@playwright/test";
import { mailpit, mailpitUp, server, signInAdmin } from "./links-server";

// Passkeys, end to end, on the Links server, whose address is localhost, where browsers allow them. Chrome's virtual
// authenticator stands in for a phone or a security key, and says yes to everything.

let admin: APIRequestContext;

test.beforeAll(async () => {
  // Signing the admin in needs Mailpit once the setup link is used.
  test.skip(!(await mailpitUp()), `Mailpit isn't running at ${mailpit}`);
  admin = await signInAdmin();
});

/** A device that makes and keeps passkeys, as a phone or a password manager does. */
async function addAuthenticator(page: Page) {
  const cdp = await page.context().newCDPSession(page);
  await cdp.send("WebAuthn.enable");
  await cdp.send("WebAuthn.addVirtualAuthenticator", {
    options: {
      protocol: "ctap2",
      transport: "internal",
      hasResidentKey: true,
      hasUserVerification: true,
      isUserVerified: true,
      automaticPresenceSimulation: true,
    },
  });
}

test("someone adds a passkey when they join, then signs in with it", async ({
  page,
}) => {
  await addAuthenticator(page);
  const made = await (
    await admin.post("/api/admin/invites", { data: { role: "reader" } })
  ).json();

  await page.goto(made.link);
  await page.getByLabel(/^Your name/).fill("Katherine");
  await page.getByRole("button", { name: "Join", exact: true }).click();

  // Just in, the one time a passkey can be added without signing in again.
  const offer = page.getByRole("dialog", { name: "Sign in faster next time?" });
  await expect(offer).toBeVisible();
  await offer.getByRole("button", { name: "Add a passkey" }).click();
  const added = page.getByRole("dialog", { name: "Passkey added" });
  await expect(added).toBeVisible();
  await added.getByRole("button", { name: "Close dialog" }).click();

  // Signed out, the passkey signs them in, with no address asked for.
  await page.getByRole("button", { name: "Menu" }).click();
  await page.getByRole("button", { name: "Sign out" }).click();
  await expect(
    page.getByRole("heading", { name: "Sign in to Lapillos" }),
  ).toBeVisible();
  await page.getByRole("button", { name: "Sign in with a passkey" }).click();
  await expect(
    page.getByRole("heading", { name: "What are you curious about?" }),
  ).toBeVisible();
  const me = await (await page.request.get(`${server}/api/me`)).json();
  expect(me.name).toBe("Katherine");

  // Under You: renamed, then removed after asking.
  await page.getByRole("button", { name: "Menu" }).click();
  await page.getByRole("link", { name: "You", exact: true }).click();
  const you = page.getByRole("main");
  const passkeys = you.getByRole("region", { name: "Passkeys" });
  await expect(passkeys).toContainText("last used");
  await passkeys.getByRole("button", { name: "Rename" }).click();
  await passkeys.getByLabel("The passkey's name").fill("Work laptop");
  await passkeys.getByRole("button", { name: "Save" }).click();
  await expect(passkeys.getByText("Work laptop")).toBeVisible();

  await passkeys.getByRole("button", { name: "Remove…" }).click();
  await expect(passkeys).toContainText("It won’t sign you in any more");
  await passkeys
    .getByRole("group", { name: "Remove Work laptop" })
    .getByRole("button", { name: "Remove" })
    .click();
  await expect(passkeys.getByText("Work laptop")).toHaveCount(0);
  expect(
    await (await page.request.get(`${server}/api/me/passkeys`)).json(),
  ).toEqual([]);
});

test("an admin sees how many passkeys someone has, and can remove them", async ({
  page,
  browser,
}) => {
  // Lin joins and adds a passkey in a browser of their own.
  const made = await (
    await admin.post("/api/admin/invites", { data: { role: "reader" } })
  ).json();
  const lins = await browser.newContext();
  const lin = await lins.newPage();
  await addAuthenticator(lin);
  await lin.goto(made.link);
  await lin.getByLabel(/^Your name/).fill("Lin");
  await lin.getByRole("button", { name: "Join", exact: true }).click();
  await lin.getByRole("button", { name: "Add a passkey" }).click();
  await expect(
    lin.getByRole("dialog", { name: "Passkey added" }),
  ).toBeVisible();
  await lins.close();

  // The admin, in this browser, by a sign-in link of their own.
  const link = await (
    await admin.post(
      `/api/admin/people/${(await (await admin.get("/api/me")).json()).id}/sign-in-link`,
    )
  ).json();
  await page.goto(link.link);
  await page.getByRole("button", { name: "Sign in", exact: true }).click();
  // A link is offered a passkey too, which can wait.
  await page
    .getByRole("dialog", { name: "Sign in faster next time?" })
    .getByRole("button", { name: "Not now" })
    .click();
  await page.getByRole("button", { name: "Menu" }).click();
  await page.getByRole("link", { name: "People" }).click();
  const people = page
    .getByRole("main")
    .getByRole("region", { name: "Everyone" });
  // Their own row, not the choices in its menu.
  const row = people.locator(".rows > li").filter({ hasText: /^Lin/ });
  await expect(row).toContainText("1 passkey");
  await row.getByRole("button", { name: "More for Lin" }).click();
  await row.getByRole("button", { name: "Remove their passkeys…" }).click();
  await row.getByRole("button", { name: "Remove 1 passkey" }).click();
  await expect(row).toContainText("Removed 1 passkey.");
  await expect(row).not.toContainText("· 1 passkey");
});
