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

  askingForDailyCap()(null);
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
  const said = (code, now) =>
    dailyCapMessage({ code, resetsAt }, new Date(now)).replace(/\s/g, " ");
  assert.equal(
    said("personDailyCap", "2026-12-25T09:00:00"),
    "You've reached your daily cap for AI writing. You can write again today at 7:00 PM.",
  );
  assert.equal(
    said("appDailyCap", "2026-12-24T20:00:00"),
    "Everyone together has reached Lapillos's daily cap for AI writing. Writing starts again tomorrow at 7:00 PM.",
  );
});
