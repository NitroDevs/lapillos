import assert from 'node:assert/strict';
import { afterEach, test } from 'node:test';
import { askAbout, ConceptError, deleteJourney, LostTouchError, readLines, searchConcepts } from './ai.ts';

const bytes = (text) => new TextEncoder().encode(text);
const bodyOf = (...parts) => new ReadableStream({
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
const ask = () => collect(askAbout('j', 'c1', 'explore', new AbortController().signal));
const answerWith = (body, status = 200) => (globalThis.fetch = async () => new Response(body, { status }));

const realFetch = globalThis.fetch;
afterEach(() => (globalThis.fetch = realFetch));

test('lines survive being split anywhere, even inside a character', async () => {
  const whole = bytes('{"a":"CO₂"}\n{"b":1}\n');
  for (let cut = 1; cut < whole.length; cut++) {
    assert.deepEqual(await collect(readLines(bodyOf(whole.slice(0, cut), whole.slice(cut)))), ['{"a":"CO₂"}', '{"b":1}']);
  }
});

test('a finished stream yields its events without the end marker', async () => {
  answerWith('{"type":"text","chunk":"Hi"}\n{"type":"textComplete"}\n{"type":"done"}\n');
  const events = await ask();
  assert.deepEqual(events, [{ type: 'text', chunk: 'Hi' }, { type: 'textComplete' }]);
});

test('an error event, a dropped stream and a bad status all fail with a readable message', async () => {
  answerWith('{"type":"error","message":"Out of credit."}\n');
  await assert.rejects(ask, (e) => e instanceof ConceptError && e.message === 'Out of credit.');
  answerWith('{"type":"text","chunk":"Hi"}\n');
  await assert.rejects(ask, (e) => e instanceof LostTouchError && /dropped/.test(e.message));
  answerWith('', 409);
  await assert.rejects(ask, LostTouchError);
  answerWith('', 500);
  await assert.rejects(ask, /500/);
});


test('deleting a journey asks the server once, and says so when it is already gone', async () => {
  const asked = [];
  globalThis.fetch = async (url, init) => {
    asked.push([url, init.method]);
    return new Response(null, { status: asked.length === 1 ? 204 : 404 });
  };
  await deleteJourney('j1');
  assert.deepEqual(asked, [['/api/journeys/j1', 'DELETE']]);
  await assert.rejects(() => deleteJourney('j1'), (e) => e instanceof ConceptError && /couldn't be found/.test(e.message));
});

test('a search asks for the words as they were typed', async () => {
  let asked;
  globalThis.fetch = async (url) => {
    asked = url;
    return Response.json([]);
  };
  assert.deepEqual(await searchConcepts('C++ & more', { subject: 'History', age: null }), []);
  assert.equal(asked, '/api/search?q=C%2B%2B+%26+more&subject=History');
});

test('writing refused for being over the limit says so, rather than that the server is down', async () => {
  answerWith('', 429);
  await assert.rejects(
    ask,
    (e) => e instanceof ConceptError && !(e instanceof LostTouchError) && /as much writing as Lapillos allows/.test(e.message),
  );
});
