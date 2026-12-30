import { expect, test, type Page } from "@playwright/test";

// Collapsing hides a branch behind the stone it grew from. The scripted model writes the journey, and a copy of its file
// is given branches of its own, as exploring for a long time would.

const card = (page: Page) => page.locator('article.card[aria-hidden="false"]');
const stone = (page: Page, name: string) =>
  page
    .locator('button.pebble:not([aria-hidden="true"])')
    .filter({ has: page.getByText(name, { exact: true }) });
const node = (page: Page, name: string) =>
  page
    .locator(".react-flow__node:not(.folded)")
    .filter({ has: page.getByText(name, { exact: true }) });

/** Opens a journey whose start has some branches, each with some leaves, and a Cross-link from the first leaf to the last. */
async function openBranches(page: Page, branches: number, leaves: number) {
  await page.emulateMedia({ reducedMotion: "reduce" });
  await page.goto("/");
  await page
    .getByLabel("What are you curious about?")
    .fill(`Basalt x${Date.now().toString(36)}`);
  await page.getByRole("button", { name: "Explore", exact: true }).click();
  await expect(card(page).getByRole("status")).toHaveText("Reading");
  // Its Related Topics come a moment after its text, and the file is to have them.
  await expect(
    card(page).getByRole("button", { name: "More topics" }),
  ).toBeEnabled();
  const id = /\/journeys\/([\w-]+)/.exec(page.url())![1];
  const file = await (
    await page.request.get(`/api/journeys/${id}/export`)
  ).json();
  const start = file.concepts.find((c: any) => c.parentId === null);
  const topic = file.concepts.find((c: any) => c.status === "Unexplored");
  file.concepts = [start];
  const add = (name: string, parentId: string, side: number) => {
    const made = {
      ...start,
      id: `c9${file.concepts.length}`,
      name,
      parentId,
      side,
      origin: topic.origin,
      why: topic.why,
      suggestedAt: topic.suggestedAt,
    };
    file.concepts.push(made);
    return made.id;
  };
  const ends: string[] = [];
  for (let b = 1; b <= branches; b++) {
    const side = b % 2 ? 1 : -1;
    const from = add(`Branch ${b}`, start.id, side);
    for (let l = 1; l <= leaves; l++)
      ends.push(add(`Leaf ${b}.${l}`, from, side));
  }
  file.crossLinks = [
    {
      id: "l1",
      from: ends[0],
      to: ends.at(-1),
      label: "cools like",
      reads: "",
      createdAt: start.exploredAt,
    },
  ];
  await page.goto("/journeys");
  await page.getByLabel("Import journey").setInputFiles({
    name: "branches.json",
    mimeType: "application/json",
    buffer: Buffer.from(JSON.stringify(file)),
  });
  await expect(card(page)).toBeVisible();
  await expect(page).not.toHaveURL(new RegExp(id));
  await page.getByRole("button", { name: /^(Whole map|Map)$/ }).click();
  await expect(card(page)).toHaveCount(0);
}

test("a branch hides behind its stone, and following a Cross-link shows it again", async ({
  page,
}) => {
  await openBranches(page, 2, 2);
  // With the keyboard, from inside the branch's own stone.
  await stone(page, "Branch 2").focus();
  await page.keyboard.press("b");
  await expect(stone(page, "Leaf 2.1")).toHaveCount(0);
  await expect(stone(page, "Leaf 2.2")).toHaveCount(0);
  await expect(stone(page, "Branch 2")).toBeFocused();
  const toggle = node(page, "Branch 2").getByRole("button", {
    name: "Show 2 Concepts",
  });
  await expect(toggle).toHaveText("+2");
  await expect(toggle).toHaveAttribute("aria-expanded", "false");
  // The arrows pass over what is hidden, so there is nothing further that way.
  await page.keyboard.press("ArrowLeft");
  await expect(stone(page, "Branch 2")).toBeFocused();

  // Collapsing hides nothing from the journey: the link in the other branch still leads there.
  await stone(page, "Leaf 1.1").click();
  await card(page)
    .getByRole("button", { name: /Leaf 2\.2/ })
    .first()
    .click();
  await expect(card(page).getByRole("heading", { level: 1 })).toHaveText(
    "Leaf 2.2",
  );
  await expect(card(page)).toBeInViewport();
  await expect(stone(page, "Leaf 2.1")).toHaveCount(1);

  // Collapsing around the open Concept closes it, and gives the focus to the stone it is behind.
  await page.getByRole("button", { name: /^(Whole map|Map)$/ }).click();
  await expect(stone(page, "Leaf 2.2")).toBeFocused();
  await node(page, "Branch 2").hover();
  await node(page, "Branch 2")
    .getByRole("button", { name: "Hide 2 Concepts" })
    .click();
  await expect(stone(page, "Leaf 2.2")).toHaveCount(0);
  await expect(stone(page, "Branch 2")).toBeFocused();
  // The way back to it opens the branch.
  await page.keyboard.press("Backspace");
  await expect(card(page).getByRole("heading", { level: 1 })).toHaveText(
    "Leaf 2.2",
  );
});

test("a map of 143 Concepts starts collapsed to its branches and opens up again", async ({
  page,
}) => {
  // The start, 2 branches and 70 leaves on each.
  await openBranches(page, 2, 70);
  for (const branch of ["Branch 1", "Branch 2"]) {
    await expect(
      node(page, branch).getByRole("button", { name: "Show 70 Concepts" }),
    ).toBeVisible();
  }
  await expect(
    page.locator('button.pebble:not([aria-hidden="true"])'),
  ).toHaveCount(3);
  await page.keyboard.press("f");
  await expect(stone(page, "Branch 1")).toBeInViewport();
  await page.screenshot({ path: test.info().outputPath("collapsed.png") });
  await node(page, "Branch 1")
    .getByRole("button", { name: "Show 70 Concepts" })
    .click();
  await expect(stone(page, "Leaf 1.70")).toHaveCount(1);
  await expect(stone(page, "Leaf 2.70")).toHaveCount(0);
  // The closed map remembers the pointed stone, even when the last card read was the root.
  await stone(page, "Leaf 1.70").focus();
  await expect(stone(page, "Leaf 1.70")).toBeFocused();
  await page.reload();
  await expect(stone(page, "Leaf 1.70")).toBeInViewport();
  await expect(stone(page, "Leaf 2.70")).toHaveCount(0);
});

test("the toolbar folds before the reading card switches to mobile", async ({
  page,
}) => {
  await openBranches(page, 2, 2);
  const options = page.getByRole("button", { name: /^Map options/ });
  await page.setViewportSize({ width: 1240, height: 800 });
  await options.click();
  await expect(
    page.getByRole("checkbox", { name: /^Cross-links/ }),
  ).toBeVisible();
  await page.setViewportSize({ width: 1280, height: 800 });
  await expect(options).toHaveCount(0);
  await expect(
    page.getByRole("checkbox", { name: /^Cross-links/ }),
  ).toBeVisible();
});
