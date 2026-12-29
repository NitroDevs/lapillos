import { expect, test } from "@playwright/test";

// A Passage from a page an agent read, as a journey file carries one: the reader sees whose words they are, and can go
// to the page.
test("a paraphrased page says so and leads to the page", async ({ page }) => {
  await page.goto("/");
  await page
    .getByLabel("What are you curious about?")
    .fill(`Colonies x${Date.now().toString(36)}`);
  await page.getByRole("button", { name: "Explore", exact: true }).click();
  const card = page.locator('article.card[aria-hidden="false"]');
  await expect(card.getByRole("status")).toHaveText("Reading");
  const id = /\/journeys\/([\w-]+)/.exec(page.url())![1];
  const file = await (
    await page.request.get(`/api/journeys/${id}/export`)
  ).json();
  const start = file.concepts.find((c: any) => c.parentId === null);
  const passage = (number: number, itemKey: string, paraphrased: boolean) => ({
    number,
    source: "pages",
    title: `Harbour records ${number}`,
    text: "Tobacco paid for almost everything.",
    itemKey,
    byline: "example.org",
    retrievedAt: start.exploredAt,
    heading: null,
    paraphrased,
    visibility: "public",
  });
  start.sections[0].text = "Tobacco paid [1]. Nobody else did [2].";
  start.sections[0].passages = [
    passage(1, "https://example.org/harbour", true),
    passage(2, "https://localhost/harbour", false),
  ];
  await page.goto("/journeys");
  await page.getByLabel("Import journey").setInputFiles({
    name: "evidence.json",
    mimeType: "application/json",
    buffer: Buffer.from(JSON.stringify(file)),
  });
  await expect(page).not.toHaveURL(new RegExp(id));
  await expect(card).toBeVisible();

  const note = card.locator("aside.note");
  const cite = (n: number) =>
    card.locator(".text").getByRole("button", { name: `passage ${n}` });
  await cite(1).click();
  await expect(note).toContainText("In an agent’s words, not an excerpt:");
  await expect(note.locator("q")).toHaveCount(0);
  await expect(note.getByRole("link")).toHaveAttribute(
    "href",
    "https://example.org/harbour",
  );
  // An excerpt is quoted, and an address off the public web is no link.
  await cite(2).click();
  await expect(note.locator("q")).toContainText("Tobacco paid");
  await expect(note.getByRole("link")).toHaveCount(0);
});
