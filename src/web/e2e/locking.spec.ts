import { expect, test, type Page } from "@playwright/test";

// Locking a journey for editing, from the page's side. With no sign-in there is one Person, so a lock someone else holds
// is made here by changing the server's answer about the journey: the server's own tests check who may do what.

const unique = () => `x${Date.now().toString(36)}`;
const menu = (page: Page) => page.getByRole("list", { name: "Journey" });
const card = (page: Page) => page.locator('article.card[aria-hidden="false"]');
const bea = { id: "00000000-0000-0000-0000-0000000000be", name: "Bea" };

async function startJourney(page: Page, concept: string) {
  await page.goto("/");
  await page.getByLabel("What are you curious about?").fill(concept);
  await page.getByRole("button", { name: "Explore", exact: true }).click();
  await expect(card(page).getByRole("status")).toHaveText("Reading");
}

/** Answers for the journey as shared with everyone to add to, and locked by Bea while `locked` says so. */
async function sharedToEdit(page: Page, locked: () => boolean) {
  await page.route(/\/api\/journeys\/[0-9a-f-]{36}$/, async (route) => {
    if (route.request().method() !== "GET") return route.fallback();
    const response = await route.fetch();
    const view = await response.json();
    const until = new Date(Date.now() + 60 * 60 * 1000).toISOString();
    await route.fulfill({
      response,
      json: {
        ...view,
        sharing: "edit",
        lock: locked()
          ? { by: bea, since: new Date().toISOString(), until }
          : view.lock,
      },
    });
  });
}

test("a journey someone else locked is read only, until its owner unlocks it", async ({
  page,
}) => {
  await startJourney(page, `Pumice ${unique()}`);
  await sharedToEdit(page, () => true);
  await page.reload();
  await expect(card(page).getByRole("status")).toHaveText("Reading");

  await expect(page.getByText(/^Locked by Bea until /)).toBeVisible();
  await expect(
    card(page).getByText(
      "Bea locked it for editing, so it can’t be added to until it is unlocked.",
    ),
  ).toBeVisible();
  await expect(
    card(page).getByRole("button", { name: "Tell me more" }),
  ).toHaveCount(0);
  await page.getByRole("button", { name: "Journey", exact: true }).click();
  for (const name of ["Set goal…", "Lock for editing"])
    await expect(menu(page).getByText(name, { exact: true })).toHaveCount(0);

  // The owner may take anyone's lock off, after being asked.
  await menu(page).getByText("Unlock…", { exact: true }).click();
  await expect(
    page.getByText("Bea is working on this journey. Unlock it anyway?"),
  ).toBeVisible();
  await page.getByRole("button", { name: "Unlock", exact: true }).click();
  await expect(page.getByText(/Locked by/)).toHaveCount(0);
  await expect(
    card(page).getByRole("button", { name: "Tell me more" }),
  ).toBeEnabled();
});

test("a journey shared to edit can be locked and unlocked", async ({
  page,
}) => {
  await startJourney(page, `Scoria ${unique()}`);
  await sharedToEdit(page, () => false);
  await page.reload();
  await expect(card(page).getByRole("status")).toHaveText("Reading");

  await page.getByRole("button", { name: "Journey", exact: true }).click();
  await menu(page).getByText("Lock for editing", { exact: true }).click();
  await expect(page.getByText("Locked by you")).toBeVisible();
  // Only the reader may change it now, and they still can.
  await expect(
    card(page).getByRole("button", { name: "Tell me more" }),
  ).toBeEnabled();

  await page
    .locator(".lock-note")
    .getByRole("button", { name: "Unlock", exact: true })
    .click();
  await expect(page.getByText("Locked by you")).toHaveCount(0);
});

test("a change refused because of a lock loads the journey again", async ({
  page,
}) => {
  await startJourney(page, `Tuff ${unique()}`);
  let locked = false;
  await sharedToEdit(page, () => locked);
  await page.reload();
  await expect(card(page).getByRole("status")).toHaveText("Reading");

  // Bea locks it after the page last looked.
  await page.route(/\/tellMeMore$/, async (route) => {
    locked = true;
    await route.fulfill({
      status: 423,
      json: {
        code: "locked",
        message:
          "Bea locked this journey for editing. Only they can change it until it is unlocked.",
      },
    });
  });
  await card(page).getByRole("button", { name: "Tell me more" }).click();

  await expect(
    page
      .getByRole("alert")
      .filter({ hasText: "Bea locked this journey for editing." }),
  ).toBeVisible();
  await expect(page.getByText(/^Locked by Bea until /)).toBeVisible();
  await expect(
    card(page).getByRole("button", { name: "Tell me more" }),
  ).toHaveCount(0);
});
