import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Page } from "@playwright/test";

// How the library shows journeys: as cards and as a list. The journeys are made up, so that each kind of fact is there.

const hours = (n: number) => new Date(Date.now() - n * 3_600_000).toISOString();
const id = (n: number) => `01a27121-0000-7000-8000-00000000000${n}`;
const me = { id: "00000000-0000-0000-0000-000000000001", name: "Sam" };

const mine = [
  {
    id: id(1),
    name: "Lee Harvey Oswald",
    summary: "The man arrested for shooting President Kennedy.",
    subject: "History",
    updatedAt: hours(2),
    explored: 34,
    includes: ["Dealey Plaza", "Jack Ruby"],
    owner: me,
    access: "owner",
    sharing: "read",
    goal: "Understand what the Warren Commission left open",
    startedFrom: { id: id(2), name: "Jfk assassination" },
    ledTo: [],
  },
  {
    id: id(2),
    name: "Jfk assassination",
    summary: "The killing of the US president in Dallas in 1963.",
    subject: "History",
    updatedAt: hours(30),
    explored: 12,
    includes: ["Zapruder film"],
    owner: me,
    access: "owner",
    sharing: "private",
    startedFrom: null,
    ledTo: [
      { id: id(1), name: "Lee Harvey Oswald" },
      { id: id(3), name: "Sourdough" },
    ],
  },
  {
    id: id(3),
    name: "Sourdough",
    summary: "",
    subject: null,
    updatedAt: hours(900),
    explored: 1,
    includes: [],
    owner: me,
    access: "owner",
    sharing: "private",
    ledTo: [],
  },
];

const theirs = [
  {
    ...mine[2],
    id: id(4),
    name: "Pumice",
    subject: "EarthAndSpace",
    owner: { id: id(9), name: "Ada" },
    access: "edit",
    sharing: "edit",
  },
];

async function openLibrary(page: Page) {
  await page.route(/\/api\/journeys\?/, (route) => {
    const shared = route.request().url().includes("whose=shared");
    const journeys = shared ? theirs : mine;
    return route.fulfill({
      json: {
        total: journeys.length,
        subjects: shared
          ? [{ subject: "EarthAndSpace", count: 1 }]
          : [
              { subject: "History", count: 2 },
              { subject: null, count: 1 },
            ],
        journeys,
        archived: 0,
      },
    });
  });
  await page.goto("/journeys");
}

const showAs = (page: Page, layout: string) =>
  page
    .getByRole("group", { name: "Show as" })
    .getByRole("button", { name: layout });

/** What can be done with a journey never covers the words said of it, as cards or as a list. */
async function expectNothingCovered(page: Page) {
  const journeys = page
    .getByRole("listitem")
    .or(page.locator(".journey-list tbody tr"))
    .filter({ has: page.getByRole("link", { name: /^Overview of/ }) });
  const covered = await journeys.evaluateAll((rows) =>
    rows.map((row) => {
      const buttons = [...row.querySelectorAll("button, .overview-open")];
      const words: DOMRect[] = [];
      const texts = document.createTreeWalker(row, NodeFilter.SHOW_TEXT);
      while (texts.nextNode()) {
        const text = texts.currentNode;
        if (text.parentElement!.closest("button, .unseen")) continue;
        const range = document.createRange();
        range.selectNodeContents(text);
        words.push(...range.getClientRects());
      }
      return {
        // Overview and Delete at least.
        checked: buttons.length >= 2 && words.length > 0,
        by: buttons
          .filter((button) => {
            const b = button.getBoundingClientRect();
            return words.some(
              (w) =>
                w.left < b.right &&
                b.left < w.right &&
                w.top < b.bottom - 6 &&
                b.top + 6 < w.bottom,
            );
          })
          .map((button) => button.ariaLabel),
      };
    }),
  );
  expect(covered.length).toBeGreaterThan(0);
  for (const row of covered) expect(row).toEqual({ checked: true, by: [] });
}

async function expectWellDrawn(page: Page, name: string) {
  for (const [width, height] of [
    [1440, 900],
    [1000, 800],
    [375, 812],
  ]) {
    await page.setViewportSize({ width, height });
    expect(
      await page
        .locator("main.library")
        .evaluate((library) => library.scrollWidth - library.clientWidth),
    ).toBe(0);
    await expectNothingCovered(page);
    await page.screenshot({
      path: test.info().outputPath(`${name}-${width}.png`),
    });
  }
  await page.setViewportSize({ width: 1440, height: 900 });
  const { violations } = await new AxeBuilder({ page })
    .withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa"])
    .analyze();
  expect(violations.map((v) => v.id)).toEqual([]);
}

test("a card tells its goal, subject, size, age, sharing and links apart", async ({
  page,
}) => {
  await openLibrary(page);
  const oswald = page
    .getByRole("listitem")
    .filter({ hasText: "The man arrested" });
  await expect(oswald.locator(".goal")).toHaveText(
    "Goal: Understand what the Warren Commission left open",
  );
  await expect(oswald.locator(".facts > *")).toHaveText([
    "History",
    "34 concepts",
    "2 hours ago",
  ]);
  await expect(oswald.locator(".shared-pill")).toHaveText("Everyone can read");
  await expect(oswald.locator(".linked")).toHaveText(
    "Started from Jfk assassination",
  );
  // Nothing is said of a private journey's sharing.
  const jfk = page
    .getByRole("listitem")
    .filter({ hasText: "The killing of the US president" });
  await expect(jfk.locator(".shared-pill")).toHaveCount(0);
  await expect(jfk.locator(".linked")).toHaveText(
    "Led to 2 journeys: Lee Harvey Oswald, Sourdough",
  );
  await expectWellDrawn(page, "cards");
});

test("long names fit, and a deleted journey is no longer named by the others", async ({
  page,
}) => {
  await openLibrary(page);
  const long =
    "Donaudampfschifffahrtselektrizitätenhauptbetriebswerkbau".repeat(3);
  await page.route(/\/api\/journeys\?/, (route) =>
    route.fulfill({
      json: {
        total: 2,
        subjects: [{ subject: "History", count: 2 }],
        journeys: [
          {
            ...mine[0],
            name: `Lee Harvey Oswald ${long}`,
            goal: long,
            startedFrom: { id: id(2), name: long },
          },
          {
            ...mine[1],
            subject: "PhysicsAndChemistry",
            sharing: "edit",
            archivedAt: hours(1),
            ledTo: [{ id: id(1), name: "Lee Harvey Oswald" }],
          },
        ],
        archived: 0,
      },
    }),
  );
  await page.route(`**/api/journeys/${id(2)}`, (route) =>
    route.fulfill({ status: 204 }),
  );
  await page.reload();
  const wide = () =>
    page
      .locator("main.library")
      .evaluate((library) => library.scrollWidth - library.clientWidth);
  for (const layout of ["Cards", "List"]) {
    await showAs(page, layout).click();
    for (const width of [1440, 1251, 1250, 901, 375]) {
      await page.setViewportSize({ width, height: 800 });
      expect(await wide()).toBe(0);
      await expectNothingCovered(page);
      await page.screenshot({
        path: test.info().outputPath(`long-${layout}-${width}.png`),
      });
    }
  }
  await expect(page.getByText(`Started from ${long}`)).toBeVisible();
  await page.getByRole("button", { name: "Delete Jfk assassination" }).click();
  await page
    .getByRole("dialog")
    .getByRole("button", { name: /^Delete/ })
    .click();
  await expect(page.getByText(/Started from/)).toHaveCount(0);
  await expect(page.getByText("Lee Harvey Oswald")).toBeVisible();
});

test("a page on its way when a journey is deleted is asked for again", async ({
  page,
}) => {
  const asked: number[] = [];
  let answerLate = () => {};
  const late = new Promise<void>((resolve) => (answerLate = resolve));
  await page.route(/\/api\/journeys\?/, async (route) => {
    const skip = Number(
      new URL(route.request().url()).searchParams.get("skip"),
    );
    asked.push(skip);
    // The one asked for before the delete still counts and names the journey, and comes after it.
    if (skip === 2) await late;
    const gone = skip === 1;
    await route
      .fulfill({
        json: {
          total: gone ? 2 : 3,
          subjects: [{ subject: "History", count: gone ? 2 : 3 }],
          journeys: skip
            ? [{ ...mine[2], startedFrom: gone ? null : mine[1] }]
            : mine.slice(0, 2),
          archived: 0,
        },
      })
      .catch(() => {});
  });
  await page.route(`**/api/journeys/${id(2)}`, (route) =>
    route.fulfill({ status: 204 }),
  );
  await page.goto("/journeys");
  await expect.poll(() => asked.at(-1)).toBe(2);
  await page.getByRole("button", { name: "Delete Jfk assassination" }).click();
  await page
    .getByRole("dialog")
    .getByRole("button", { name: /^Delete/ })
    .click();
  await expect.poll(() => asked.at(-1)).toBe(1);
  await expect(page.getByRole("link", { name: /^Sourdough/ })).toBeVisible();
  answerLate();
  await expect(page.getByText("2 journeys", { exact: true })).toBeVisible();
  await expect(page.getByText(/Jfk assassination/)).toHaveCount(0);
});

test("the list orders by its headings, keeps every action, and is remembered", async ({
  page,
}) => {
  await openLibrary(page);
  await showAs(page, "List").click();
  const list = page.getByRole("table", { name: "Journeys" });
  await expect(list.getByRole("row")).toHaveCount(4);
  await expect(
    list.getByRole("columnheader", { name: "Last added to" }),
  ).toHaveAttribute("aria-sort", "descending");
  await expectWellDrawn(page, "list");

  await list.getByRole("button", { name: "Concepts" }).click();
  await expect(page).toHaveURL(/sort=Largest/);
  await expect(page.getByLabel("Order")).toHaveValue("Largest");
  await list.getByRole("button", { name: "Name", exact: true }).click();
  await expect(page).toHaveURL(/sort=Name/);
  await list.getByRole("button", { name: "Last added to" }).click();
  await expect(page).not.toHaveURL(/sort=/);
  await list.getByRole("button", { name: "Last added to" }).click();
  await expect(page).toHaveURL(/sort=Oldest/);

  await page.reload();
  await expect(showAs(page, "List")).toHaveAttribute("aria-pressed", "true");
  await list.getByRole("button", { name: "Delete Sourdough" }).click();
  await expect(page.getByRole("dialog")).toContainText("Sourdough");
  await page.keyboard.press("Escape");
  await expect(
    list.getByRole("link", { name: "Overview of Sourdough" }),
  ).toBeVisible();
  // A link, but as dark as the button beside it.
  const color = (e: Element) => getComputedStyle(e).color;
  expect(
    await list
      .getByRole("link", { name: "Overview of Sourdough" })
      .evaluate(color),
  ).toBe(
    await list
      .getByRole("button", { name: "Delete Sourdough" })
      .evaluate(color),
  );

  // Someone else's still says whose it is, and can't be deleted.
  await page.getByRole("button", { name: "Shared with me" }).click();
  await expect(list.getByRole("row", { name: /Pumice/ })).toContainText(
    "Ada’s, to read and add to",
  );
  await expect(page.getByRole("button", { name: /^Delete/ })).toHaveCount(0);

  await showAs(page, "Cards").click();
  await page.reload();
  await expect(showAs(page, "Cards")).toHaveAttribute("aria-pressed", "true");
  await expect(list).toHaveCount(0);
});
