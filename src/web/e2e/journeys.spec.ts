import { expect, test, type Page } from '@playwright/test';

// The server runs with the scripted model (see playwright.config.ts): every Concept gets the same few sentences,
// which start with its name, and its Related Topics come from a fixed list that starts Obsidian, Pumice, Tephra.

/** A word no other test uses, so that names and searches stay apart within one database. */
const unique = () => `x${Date.now().toString(36)}`;

/** The card of the open Concept: the one text a reader can see. */
const card = (page: Page) => page.locator('article.card[aria-hidden="false"]');

async function expectReading(page: Page, concept: string) {
  await expect(card(page).getByRole('heading', { level: 1 })).toHaveText(concept);
  await expect(card(page).getByRole('status')).toHaveText('Reading');
  await expect(card(page)).toContainText(`${concept} is explained here by the scripted model`);
}

/** Starts a Knowledge Journey from the start page and waits until its first Concept is written. */
async function startJourney(page: Page, concept: string) {
  await page.goto('/');
  await page.getByLabel('What are you curious about?').fill(concept);
  await page.getByRole('button', { name: 'Explore', exact: true }).click();
  await expectReading(page, concept);
}

const journeyIdIn = (url: string) => /\/journeys\/([\w-]+)/.exec(url)![1];

test('a search result opens its journey at the Concept found', async ({ page }) => {
  const root = `Volcano ${unique()}`;
  await startJourney(page, root);
  const journeyId = journeyIdIn(page.url());

  await page.getByRole('button', { name: /^Obsidian/ }).click();
  await expectReading(page, 'Obsidian');

  await page.getByRole('button', { name: 'All journeys' }).click();
  await page.getByLabel('Search your journeys').fill('obsid');
  const found = page.getByRole('list', { name: 'Concepts found' }).getByRole('link').filter({ hasText: root });
  await expect(found).toHaveCount(1);
  await expect(found.locator('strong')).toHaveText('Obsidian');
  await expect(found.locator('mark')).toHaveText(['Obsidian']);
  await page.screenshot({ path: test.info().outputPath('search-results.png') });

  await found.click();

  await expectReading(page, 'Obsidian');
  await expect(page).toHaveURL(`/journeys/${journeyId}`);
  await page.screenshot({ path: test.info().outputPath('opened-at-concept.png') });
});

test('searching for a word nobody explored says so', async ({ page }) => {
  await startJourney(page, `Volcano ${unique()}`);
  await page.getByRole('button', { name: 'All journeys' }).click();

  await page.getByLabel('Search your journeys').fill('zeolite');

  await expect(page.getByText('No explored concept mentions “zeolite”.')).toBeVisible();
});

test('a journey is deleted for good only after confirming', async ({ page, request }) => {
  const root = `Cinder cone ${unique()}`;
  await startJourney(page, root);
  const journeyId = journeyIdIn(page.url());
  const deleteJourney = page.locator('.masthead').getByRole('button', { name: 'Delete journey' });
  const dialog = page.getByRole('dialog', { name: `Delete “${root}” for good?` });

  await deleteJourney.click();
  await expect(dialog).toContainText('Its one explored concept goes with it');
  await page.screenshot({ path: test.info().outputPath('delete-dialog.png') });
  await dialog.getByRole('button', { name: 'Keep it' }).click();
  await expect(dialog).toBeHidden();
  await expectReading(page, root);

  // Escape keeps it too.
  await deleteJourney.click();
  await expect(dialog).toBeVisible();
  await page.keyboard.press('Escape');
  await expect(dialog).toBeHidden();
  expect((await request.get(`/api/journeys/${journeyId}`)).status()).toBe(200);

  await deleteJourney.click();
  await dialog.getByRole('button', { name: 'Delete journey' }).click();

  await expect(page).toHaveURL('/');
  await expect(page.getByLabel('What are you curious about?')).toBeVisible();
  await expect(page.getByRole('link', { name: root })).toHaveCount(0);
  expect((await request.get(`/api/journeys/${journeyId}`)).status()).toBe(404);
  expect(await (await request.get(`/api/search?q=${encodeURIComponent(root.split(' ').at(-1)!)}`)).json()).toEqual([]);
  await page.screenshot({ path: test.info().outputPath('after-delete.png') });

  // Back does not return to the journey that is gone.
  await page.goBack();
  await expect(card(page)).toHaveCount(0);
});
