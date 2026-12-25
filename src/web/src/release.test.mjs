import assert from "node:assert/strict";
import { test } from "node:test";
import { releaseLink } from "./release.ts";

const releases = "https://github.com/NitroDevs/lapillos/releases";

test("the app links to the notes of the release it was built from", () => {
  assert.deepEqual(releaseLink("v2026.12.24.2"), {
    label: "v2026.12.24.2: what’s new",
    href: `${releases}/tag/v2026.12.24.2`,
    note: undefined,
  });
  // From a working copy, the last release and how far past it.
  const local = releaseLink("v2026.12.25-14-g1a2b3c4");
  assert.equal(local.href, `${releases}/tag/v2026.12.25`);
  assert.equal(local.note, "With 14 changes made since");
  assert.equal(
    releaseLink("v2026.12.25-1-g1a2b3c4").note,
    "With 1 change made since",
  );
});

test("a build that doesn’t know its release links to all of them", () => {
  for (const unknown of ["", "main", "v2026.12.25/../../x"])
    assert.deepEqual(releaseLink(unknown), {
      label: "Releases",
      href: releases,
    });
});
