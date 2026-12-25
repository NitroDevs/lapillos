import type { Locator } from "@playwright/test";

/** Turns the open card to one of its tabs: Read, Sources or Assets. */
export const turnTo = (card: Locator, tab: "Read" | "Sources" | "Assets") =>
  card.getByRole("tab", { name: new RegExp(`^${tab}`) }).click();

export const openTopicMenu = (card: Locator) =>
  card.getByRole("button", { name: "More for this Concept" }).click();

/** Chooses something from the open card's own menu. */
export async function chooseInTopic(card: Locator, name: string) {
  await openTopicMenu(card);
  await card.getByRole("button", { name }).click();
}
