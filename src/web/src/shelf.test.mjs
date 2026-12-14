import assert from "node:assert/strict";
import { test } from "node:test";
import {
  addressOfLibrary,
  byPeriod,
  libraryIn,
  periodOf,
  WHOLE_LIBRARY,
} from "./shelf.ts";

test("the address carries what the library shows", () => {
  const view = {
    search: "pumice & ash",
    subject: "History",
    age: "Older",
    sort: "Largest",
    whose: "shared",
    archived: false,
  };
  const [pathname, search] = addressOfLibrary(view).split("?");
  assert.deepEqual(libraryIn({ pathname, search: `?${search}` }), view);

  const archived = { ...WHOLE_LIBRARY, archived: true };
  assert.equal(addressOfLibrary(archived), "/journeys?archived=true");
  assert.deepEqual(
    libraryIn({ pathname: "/journeys", search: "?archived=true" }),
    archived,
  );
  // Only the reader's own journeys are archived.
  assert.equal(
    libraryIn({ pathname: "/journeys", search: "?whose=shared&archived=true" })
      .archived,
    false,
  );

  assert.equal(addressOfLibrary(WHOLE_LIBRARY), "/journeys");
  assert.deepEqual(
    libraryIn({ pathname: "/journeys", search: "" }),
    WHOLE_LIBRARY,
  );
});

test("an address the library does not understand shows everything", () => {
  assert.deepEqual(
    libraryIn({
      pathname: "/journeys",
      search: "?subject=Alchemy&age=x&sort=toString",
    }),
    WHOLE_LIBRARY,
  );
  assert.equal(libraryIn({ pathname: "/journeys/j-1", search: "" }), null);
  assert.equal(libraryIn({ pathname: "/", search: "" }), null);
});

test("periods are finer for recent dates", () => {
  const now = new Date(2026, 11, 12, 9);
  const period = (...date) => periodOf(new Date(...date), now);
  assert.equal(period(2026, 11, 12, 0), "Today");
  assert.equal(period(2026, 11, 11, 23), "Yesterday");
  assert.equal(period(2026, 11, 6), "Past week");
  assert.equal(period(2026, 11, 5), "Earlier this month");
  assert.equal(period(2026, 10, 30), "November 2026");
  assert.equal(period(2026, 0, 1), "January 2026");
  assert.equal(period(2025, 11, 31), "2025");
});

test("journeys are split where the period changes", () => {
  const at = (...date) => ({ updatedAt: new Date(...date).toISOString() });
  const groups = byPeriod(
    [at(2026, 11, 12, 8), at(2026, 11, 12, 7), at(2024, 5, 1), at(2024, 2, 1)],
    new Date(2026, 11, 12, 9),
  );
  assert.deepEqual(
    groups.map((g) => [g.period, g.journeys.length]),
    [
      ["Today", 2],
      ["2024", 2],
    ],
  );
});
