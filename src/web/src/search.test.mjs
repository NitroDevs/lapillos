import assert from "node:assert/strict";
import { test } from "node:test";
import { addressOf, placeIn } from "./address.ts";
import { excerptParts } from "./search.ts";

test("an excerpt splits into plain text and matching words", () => {
  assert.deepEqual(
    excerptParts("Open the \u0002pores\u0003 of \u0002leaves\u0003…"),
    [
      { text: "Open the ", match: false },
      { text: "pores", match: true },
      { text: " of ", match: false },
      { text: "leaves", match: true },
      { text: "…", match: false },
    ],
  );
  assert.deepEqual(excerptParts("No match here"), [
    { text: "No match here", match: false },
  ]);
  assert.deepEqual(excerptParts(""), []);
});

test("an address names a journey, and can name the Concept to open it at", () => {
  assert.equal(addressOf("j-1"), "/journeys/j-1");
  assert.equal(addressOf("j-1", "c42"), "/journeys/j-1?concept=c42");
  assert.deepEqual(
    placeIn({ pathname: "/journeys/j-1", search: "?concept=c42" }),
    { journeyId: "j-1", conceptId: "c42" },
  );
  assert.deepEqual(placeIn({ pathname: "/journeys/j-1", search: "" }), {
    journeyId: "j-1",
    conceptId: null,
  });
  assert.deepEqual(placeIn({ pathname: "/", search: "?concept=c42" }), {
    journeyId: null,
    conceptId: null,
  });
});
