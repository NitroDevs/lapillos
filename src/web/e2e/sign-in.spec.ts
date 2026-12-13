import { expect, test, type Page } from '@playwright/test';

// The server for these tests runs with no sign-in, so the first test uses it as it is. The others answer the sign-in
// requests here, to show the pages for the other modes and for a reader; the server's own tests cover what it does.

const menu = (page: Page) => page.getByRole('list', { name: 'Menu' });

const reader = { id: 'p2', name: 'Grace', email: 'grace@example.test', emailConfirmed: true, role: 'reader' };

/** Answers GET /api/sign-in with this, as a server in another mode would. */
const signInAs = (page: Page, status: object) =>
  page.route('**/api/sign-in', (route) => route.fulfill({ json: { emailLinks: false, accessEmail: null, ...status } }));

test('with no sign-in, the owner names themself under You', async ({ page }) => {
  await page.goto('/');
  const before = (await (await page.request.get('/api/me')).json()).name;
  await page.getByRole('button', { name: 'Menu' }).click();
  await expect(menu(page).getByRole('button')).toHaveText(['AI models', 'Costs', 'You']);

  await menu(page).getByRole('button', { name: 'You' }).click();
  const you = page.getByRole('dialog', { name: 'You' });
  await expect(you).toContainText('Admin');
  // No sessions with no sign-in: everyone is the owner.
  await expect(you.getByRole('heading', { name: "Where you're signed in" })).toHaveCount(0);
  await you.getByRole('textbox', { name: 'Your name' }).fill('Ada Tester');
  await you.getByRole('button', { name: 'Save' }).click();
  await expect(you).toContainText('Saved.');
  expect((await (await page.request.get('/api/me')).json()).name).toBe('Ada Tester');
  await page.screenshot({ path: test.info().outputPath('you.png') });

  // Put back, as the other tests share the owner.
  await page.request.put('/api/me', { data: { name: before || 'Reader' } });
});

test('a reader is offered no admin choices', async ({ page }) => {
  await signInAs(page, { mode: 'links', person: reader });
  await page.goto('/');
  await expect(page.getByRole('heading', { name: 'What are you curious about?' })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Change model' })).toHaveCount(0);
  await page.getByRole('button', { name: 'Menu' }).click();
  await expect(menu(page).getByRole('button')).toHaveText(['You', 'Sign out']);

  await page.goto('/journeys');
  await page.getByRole('button', { name: 'Menu' }).click();
  await expect(menu(page).getByRole('button')).toHaveText(['New journey', 'You', 'Sign out']);
});

test('signed out, the app says how to get in', async ({ page }) => {
  await signInAs(page, { mode: 'links', person: null });
  await page.goto('/journeys');
  await expect(page.getByRole('heading', { name: 'Sign in to Lapillos' })).toBeVisible();
  await expect(page.getByText('Ask its admin for a sign-in link')).toBeVisible();
});

test("let in by Access but not invited, the app says who isn't", async ({ page }) => {
  await signInAs(page, { mode: 'access', person: null, accessEmail: 'stranger@example.test' });
  await page.goto('/');
  await expect(page.getByRole('heading', { name: "You haven't been invited yet" })).toBeVisible();
  await expect(page.getByText('stranger@example.test')).toBeVisible();
});

test('an invite says what it is, and does nothing until accepted', async ({ page }) => {
  let joined = false;
  const accepted: unknown[] = [];
  await page.route('**/api/sign-in', (route) =>
    route.fulfill({ json: { mode: 'links', emailLinks: false, accessEmail: null, person: joined ? reader : null } }));
  await page.route('**/api/invites/look', (route) =>
    route.fulfill({
      json: { setup: false, role: 'reader', invitedBy: 'Ada', note: null, expiresAt: '2026-12-20T12:00:00Z', email: null },
    }));
  await page.route('**/api/invites/accept', async (route) => {
    accepted.push(route.request().postDataJSON());
    joined = true;
    await route.fulfill({ json: reader });
  });

  await page.goto('/invite#a-token-from-the-link');
  await expect(page.getByRole('heading', { name: 'Join Lapillos' })).toBeVisible();
  await expect(page.getByText('Ada invited you to Lapillos as a reader.')).toBeVisible();
  expect(accepted).toEqual([]);
  await page.screenshot({ path: test.info().outputPath('invite.png') });

  await page.getByLabel(/^Your name/).fill('Grace');
  await page.getByRole('button', { name: 'Join', exact: true }).click();

  await expect(page.getByRole('heading', { name: 'What are you curious about?' })).toBeVisible();
  await expect(page).toHaveURL('/');
  expect(accepted).toEqual([{ token: 'a-token-from-the-link', name: 'Grace' }]);
});

test('a used link says so', async ({ page }) => {
  await page.route('**/api/invites/look', (route) =>
    route.fulfill({ status: 410, json: { code: 'linkUsed', message: 'This link has been used.' } }));
  await page.goto('/setup#an-old-token');
  await expect(page.getByRole('heading', { name: "This link doesn't work" })).toBeVisible();
  await expect(page.getByRole('alert')).toHaveText('This link has been used.');
});

test('with sign-in on, choices about a held database need the code from the log', async ({ page }) => {
  const held = {
    state: 'held', file: 'lapillos.db', version: 0, supportedVersion: 11, problem: 'unstamped', message: null,
    size: 4096, modifiedAt: '2026-12-13T04:52:54Z', replaced: null, codeRequired: true,
  };
  const asked: unknown[] = [];
  await page.route('**/api/database', (route) => route.fulfill({ json: held }));
  await page.route('**/api/database/rename', async (route) => {
    asked.push(route.request().postDataJSON());
    await route.fulfill({
      json: { ...held, state: 'ready', replaced: { action: 'renamed', renamedTo: 'lapillos-v0.db', at: '', atStartup: false } },
    });
  });

  await page.goto('/');
  const code = page.getByRole('textbox', { name: /^Code from the server's log/ });
  await code.fill('ABCD EFGH JKLM');
  await expect(page.getByRole('link', { name: 'Download' })).toHaveAttribute('href', '/api/database/copy?code=ABCD%20EFGH%20JKLM');
  await page.getByRole('button', { name: 'Keep it' }).click();

  await expect(page.getByRole('heading', { name: 'Lapillos has a new database' })).toBeVisible();
  expect(asked).toEqual([{ confirm: 'lapillos.db', code: 'ABCD EFGH JKLM' }]);
});
