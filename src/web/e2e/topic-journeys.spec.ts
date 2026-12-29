import { expect, test, type Page } from "@playwright/test";
import { chooseInTopic } from "./card";

// A journey started from a topic, from its card: set up as a new journey is, and linked both ways.

const unique = () => `x${Date.now().toString(36)}`;
const card = (page: Page) => page.locator('article.card[aria-hidden="false"]');

test("a topic starts a journey of its own, with a goal, and more than one", async ({
  page,
}) => {
  const name = `Scoria ${unique()}`;
  await page.goto("/");
  await page.getByLabel("What are you curious about?").fill(name);
  await page.locator(".source-picker summary").click();
  const wikipedia = page.getByRole("checkbox", { name: /Use Wikipedia/ });
  if (!(await wikipedia.isChecked())) await wikipedia.check();
  await page.getByRole("button", { name: "Explore", exact: true }).click();
  await expect(card(page).getByRole("status")).toHaveText("Reading");

  await chooseInTopic(card(page), "Start a journey from here…");
  const dialog = page.getByRole("dialog", {
    name: "Start a journey from here",
  });
  // It starts with the topic's name and the first journey's Sources, and the goal is where to type.
  await expect(dialog.getByLabel("Starts with")).toHaveValue(name);
  await expect(
    dialog.getByRole("checkbox", { name: "Wikipedia" }),
  ).toBeChecked();
  const goal = dialog.getByLabel(
    "What do you want this journey to help you understand?",
  );
  await expect(goal).toBeFocused();
  await expect(
    dialog.getByRole("checkbox", { name: /Knows where it came from/ }),
  ).not.toBeChecked();

  await goal.fill("How it forms in cinder cones");
  await dialog
    .getByRole("checkbox", { name: /Knows where it came from/ })
    .check();
  await dialog.getByRole("button", { name: "Start the journey" }).click();
  await expect(
    page.getByRole("heading", { name: `Started a journey: ${name}` }),
  ).toBeVisible();
  await page.getByRole("button", { name: "Stay here" }).click();
  const startedHere = card(page).locator(".journey-links");
  await expect(startedHere).toContainText("Journeys started here");

  // A second start makes another journey, and the form says so first.
  await chooseInTopic(card(page), "Start a journey from here…");
  await expect(dialog).toContainText("You started 1 journey from this topic");
  await dialog.getByLabel("Starts with").fill(`${name} in fiction`);
  await dialog.getByRole("button", { name: "Start the journey" }).click();
  await page.getByRole("button", { name: "Open it" }).click();

  await expect(card(page).getByRole("heading", { level: 1 })).toHaveText(
    `${name} in fiction`,
  );
  await expect(card(page).getByRole("status")).toHaveText("Reading");
  const back = card(page).locator(".journey-links");
  await expect(back).toContainText(`Started from ${name}`);
  await back.getByRole("button", { name, exact: true }).click();
  await expect(card(page).getByRole("heading", { level: 1 })).toHaveText(name);
  await expect(card(page).locator(".journey-links li")).toHaveCount(2);
});
