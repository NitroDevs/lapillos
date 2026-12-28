import { expect, test } from "@playwright/test";

test("preview a grouping and change its limits without starting a journey", async ({
  page,
}) => {
  await page.goto("/");
  const concept = page.getByLabel("What are you curious about?");
  await concept.fill("Glass");
  await page.getByRole("button", { name: /Give it a goal/ }).click();
  const goal = page.getByLabel(
    "What do you want this journey to help you understand?",
  );
  await goal.fill("Compare types of glass");
  await page.getByRole("button", { name: /Plan a journey/ }).click();
  const dialog = page.getByRole("dialog", { name: "Plan a journey" });
  await dialog.getByRole("button", { name: "Preview plan" }).click();
  await expect(dialog.getByRole("listitem")).toHaveCount(3);
  await expect(dialog.getByRole("slider")).toHaveCount(4);
  const children = dialog.getByRole("slider", { name: "Children" });
  await expect(children).toHaveValue("6");
  await children.press("Home");
  await expect(children).toHaveValue("1");
  await expect(
    dialog
      .locator(".plan-limit")
      .filter({ hasText: "Children" })
      .locator("strong"),
  ).toHaveText("1");
  await expect(dialog.getByRole("listitem")).toHaveCount(0);
  await dialog.getByLabel("Approach").selectOption("Collection");
  await dialog.getByLabel("Group by").fill("By use");
  await dialog.getByRole("button", { name: "Preview plan" }).click();
  await expect(
    dialog.getByRole("heading", { name: "Collection · By use" }),
  ).toBeVisible();
  await expect(dialog.getByRole("alert")).toContainText("Allow 2 children");
  await page.keyboard.press("Escape");
  await expect(dialog).toHaveCount(0);
  await expect(concept).toHaveValue("Glass");
  await expect(goal).toHaveValue("Compare types of glass");
});
