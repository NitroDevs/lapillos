import assert from "node:assert/strict";
import { afterEach, test } from "node:test";
import {
  askAbout,
  checkModel,
  ConceptError,
  deleteJourney,
  fetchJourney,
  importJourney,
  journeyAssets,
  onLockedOut,
  LostTouchError,
  nameOwners,
  onDatabaseHeld,
  onSignInExpired,
  OutOfQuotaError,
  readLines,
  restoreVersion,
  searchConcepts,
  SignInExpiredError,
  switchModel,
  writeAfresh,
} from "./ai.ts";
import { askingForDailyCap, current } from "./dailyCap.ts";

const bytes = (text) => new TextEncoder().encode(text);
const bodyOf = (...parts) =>
  new ReadableStream({
    start(c) {
      for (const part of parts) c.enqueue(part);
      c.close();
    },
  });
const collect = async (items) => {
  const all = [];
  for await (const item of items) all.push(item);
  return all;
};
const ask = () =>
  collect(askAbout("j", "c1", "explore", new AbortController().signal));
const answerWith = (body, status = 200) =>
  (globalThis.fetch = async () => new Response(body, { status }));

const realFetch = globalThis.fetch;
afterEach(() => (globalThis.fetch = realFetch));

test("lines survive being split anywhere, even inside a character", async () => {
  const whole = bytes('{"a":"CO₂"}\n{"b":1}\n');
  for (let cut = 1; cut < whole.length; cut++) {
    assert.deepEqual(
      await collect(readLines(bodyOf(whole.slice(0, cut), whole.slice(cut)))),
      ['{"a":"CO₂"}', '{"b":1}'],
    );
  }
});

test("a finished stream yields its events without the end marker", async () => {
  answerWith(
    '{"type":"text","chunk":"Hi"}\n{"type":"textComplete"}\n{"type":"done"}\n',
  );
  const events = await ask();
  assert.deepEqual(events, [
    { type: "text", chunk: "Hi" },
    { type: "textComplete" },
  ]);
});

test("an error event, a dropped stream and a bad status all fail with a readable message", async () => {
  answerWith('{"type":"error","message":"Out of credit."}\n');
  await assert.rejects(
    ask,
    (e) => e instanceof ConceptError && e.message === "Out of credit.",
  );
  answerWith('{"type":"text","chunk":"Hi"}\n');
  await assert.rejects(
    ask,
    (e) => e instanceof LostTouchError && /dropped/.test(e.message),
  );
  answerWith("", 409);
  await assert.rejects(ask, LostTouchError);
  answerWith("", 500);
  await assert.rejects(ask, /500/);
});

test("a provider out of credit fails with its name, so the reader can be offered another", async () => {
  answerWith(
    '{"type":"error","message":"OpenAI says this account is out of credit.","code":"outOfQuota","provider":"OpenAI"}\n',
  );
  await assert.rejects(
    ask,
    (e) =>
      e instanceof OutOfQuotaError &&
      e.provider === "OpenAI" &&
      /out of credit/.test(e.message),
  );
  answerWith('{"type":"error","message":"Something else."}\n');
  await assert.rejects(
    ask,
    (e) => e instanceof ConceptError && !(e instanceof OutOfQuotaError),
  );
});

test("a daily cap that stops writing part way starts again when the server says", async () => {
  // Not midnight in UTC, as the server's day may start at another time zone's.
  const resetsAt = new Date(Date.now() + 90 * 60_000);
  answerWith(
    `{"type":"error","message":"Reached.","code":"appDailyCap","resetsAt":"${resetsAt.toISOString()}"}\n`,
  );
  try {
    await assert.rejects(ask, ConceptError);
    assert.deepEqual(current(), { code: "appDailyCap", resetsAt });
  } finally {
    // Its timer would keep the tests running until then.
    askingForDailyCap()(null);
  }
});

test("a switch the server refuses comes back with where each provider stands", async () => {
  const models = { current: "OpenAI", models: [] };
  let asked;
  globalThis.fetch = async (url, init) => {
    asked = [url, init.method, init.body];
    return Response.json(models, { status: 409 });
  };
  assert.deepEqual(await switchModel("Gemini"), { switched: false, models });
  assert.deepEqual(asked, [
    "/api/models/current",
    "PUT",
    '{"provider":"Gemini"}',
  ]);
});

test("checking a provider again too soon says to wait, not that the server is down", async () => {
  answerWith("", 429);
  await assert.rejects(
    () => checkModel("OpenAI"),
    (e) => e instanceof ConceptError && /a few seconds/.test(e.message),
  );
});

test("deleting a journey asks the server once, and says so when it is already gone", async () => {
  const asked = [];
  globalThis.fetch = async (url, init) => {
    asked.push([url, init.method]);
    return new Response(null, { status: asked.length === 1 ? 204 : 404 });
  };
  await deleteJourney("j1");
  assert.deepEqual(asked, [["/api/journeys/j1", "DELETE"]]);
  await assert.rejects(
    () => deleteJourney("j1"),
    (e) => e instanceof ConceptError && /couldn't be found/.test(e.message),
  );
});

test("a search asks for the words as they were typed", async () => {
  let asked;
  globalThis.fetch = async (url) => {
    asked = url;
    return Response.json([]);
  };
  assert.deepEqual(
    await searchConcepts("C++ & more", { subject: "History", age: null }),
    [],
  );
  assert.equal(asked, "/api/search?q=C%2B%2B+%26+more&subject=History");
});

test("writing refused for being over the limit says so, rather than that the server is down", async () => {
  answerWith("", 429);
  await assert.rejects(
    ask,
    (e) =>
      e instanceof ConceptError &&
      !(e instanceof LostTouchError) &&
      /as much writing as Lapillos allows/.test(e.message),
  );
});

test("every request says it comes from a script, so that Cloudflare answers 401 rather than redirecting it", async () => {
  const asked = [];
  globalThis.fetch = async (url, init) => {
    asked.push(new Headers(init.headers).get("X-Requested-With"));
    return Response.json({ id: "j1" });
  };
  await fetchJourney("j1");
  await switchModel("Gemini");
  await importJourney(new File(["{}"], "j.json"));
  assert.deepEqual(asked, [
    "XMLHttpRequest",
    "XMLHttpRequest",
    "XMLHttpRequest",
  ]);
});

test("a sign-in that has run out says so, and tells the app, whoever answered 401", async () => {
  let heard = 0;
  const stop = onSignInExpired(() => heard++);
  answerWith(
    JSON.stringify({ code: "signInExpired", message: "Sign in again." }),
    401,
  );
  await assert.rejects(() => fetchJourney("j1"), SignInExpiredError);
  // Cloudflare's own answer has a body of its own.
  answerWith("<html>Unauthorized</html>", 401);
  await assert.rejects(ask, SignInExpiredError);
  stop();
  await assert.rejects(ask, SignInExpiredError);
  assert.equal(heard, 2);
});

test("Access's refusals say why, in the server's words", async () => {
  answerWith(
    JSON.stringify({
      code: "accessRefused",
      message: "This address may not use Lapillos.",
    }),
    403,
  );
  await assert.rejects(
    () => fetchJourney("j1"),
    (e) =>
      e instanceof ConceptError &&
      e.message === "This address may not use Lapillos.",
  );
  answerWith("", 403);
  await assert.rejects(() => fetchJourney("j1"), /403/);
});

test("writing afresh yields which part is being written, then the new version", async () => {
  let asked;
  globalThis.fetch = async (url, init) => {
    asked = [url, init.method];
    return new Response(
      '{"type":"rewriting","section":0}\n{"type":"text","chunk":"New."}\n{"type":"rewritten","section":0}\n' +
        '{"type":"refreshed","version":2,"writtenAt":"2026-12-13T05:00:00Z"}\n{"type":"done"}\n',
    );
  };
  const events = await collect(
    writeAfresh("j", "c1", new AbortController().signal),
  );
  assert.deepEqual(asked, ["/api/journeys/j/concepts/c1/refresh", "POST"]);
  assert.deepEqual(
    events.map((e) => e.type),
    ["rewriting", "text", "rewritten", "refreshed"],
  );
  assert.equal(events.at(-1).version, 2);
});

test("bringing back a version asks for that one", async () => {
  let asked;
  globalThis.fetch = async (url, init) => {
    asked = [url, init.method];
    return Response.json([{ version: 1, current: true }]);
  };
  assert.deepEqual(await restoreVersion("j", "c1", 1), [
    { version: 1, current: true },
  ]);
  assert.deepEqual(asked, [
    "/api/journeys/j/concepts/c1/versions/1/restore",
    "POST",
  ]);
});

test("a request refused because the server holds its database tells the app, so it can ask what to do", async () => {
  const database = {
    state: "held",
    file: "lapillos.db",
    message: "Made before versions.",
  };
  let heard = null;
  const stop = onDatabaseHeld((status) => (heard = status));
  answerWith(
    JSON.stringify({
      code: "databaseVersionUnsupported",
      message: "Made before versions.",
      database,
    }),
    409,
  );
  await assert.rejects(
    () => fetchJourney("j1"),
    (e) => e instanceof ConceptError && !(e instanceof LostTouchError),
  );
  stop();
  assert.deepEqual(heard, database);
  // Any other 409 means what it did.
  answerWith("", 409);
  await assert.rejects(ask, LostTouchError);
});

test("a refused Asset write reports the lock once and keeps the server message", async () => {
  let heard = 0;
  const stop = onLockedOut(() => heard++);
  try {
    answerWith(
      JSON.stringify({ code: "locked", message: "Ada holds the lock." }),
      423,
    );
    await assert.rejects(
      journeyAssets("j1").associate("a1", "c1", true),
      /Ada holds the lock/,
    );
    assert.equal(heard, 1);
  } finally {
    stop();
  }
});

test("a name leads to the explored Concept that has it, or the one it was merged into", () => {
  const concept = (id, name, status, mergedNames) => ({
    id,
    name,
    status,
    mergedNames,
  });
  const ownerOf = nameOwners([
    concept("kept", "Big", "Unexplored", ["Big (1988 film)", "Splash"]),
    concept("splash", "Splash", "Reading"),
    concept("left", "Big (1988 film)", "Unexplored"),
    concept("plain", "Zoltar", "Unexplored"),
  ]);
  assert.equal(ownerOf(" big (1988 Film)").id, "kept");
  assert.equal(ownerOf("Big").id, "kept");
  assert.equal(ownerOf("Splash").id, "splash");
  assert.equal(ownerOf("Zoltar"), undefined);
});
