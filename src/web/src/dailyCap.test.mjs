import assert from "node:assert/strict";
import { test } from "node:test";
import {
  askingForDailyCap,
  current,
  dailyCapMessage,
  noteDailyCap,
  resetAfter,
} from "./dailyCap.ts";

test("an answer asked for before a cap was reached doesn't undo it", () => {
  const cap = {
    code: "personDailyCap",
    resetsAt: new Date(Date.now() + 1000),
  };
  const older = askingForDailyCap();
  noteDailyCap(cap);
  older(null);
  assert.deepEqual(current(), cap);

  const first = askingForDailyCap();
  askingForDailyCap()(null);
  assert.equal(current(), null);
  first(cap);
  assert.equal(current(), null);
});

test("writing starts again when the server says, or at midnight in UTC", () => {
  const now = new Date("2026-12-25T21:30:10Z");
  assert.equal(
    resetAfter("8990", now).toISOString(),
    "2026-12-26T00:00:00.000Z",
  );
  assert.equal(resetAfter(null, now).toISOString(), "2026-12-26T00:00:00.000Z");
  assert.equal(
    resetAfter("soon", now).toISOString(),
    "2026-12-26T00:00:00.000Z",
  );
});

test("a cap says whose it is, and when writing starts again by the reader's own clock", () => {
  // Written without a zone, so in the time of whoever runs this.
  const resetsAt = new Date("2026-12-25T19:00:00");
  const said = (code) =>
    dailyCapMessage({ code, resetsAt }).replace(/\s/g, " ");
  assert.equal(
    said("personDailyCap"),
    "You've reached your daily cap for AI writing. You can write again at 7:00 PM.",
  );
  assert.equal(
    said("appDailyCap"),
    "Everyone together has reached Lapillos's daily cap for AI writing. Writing starts again at 7:00 PM.",
  );
});
