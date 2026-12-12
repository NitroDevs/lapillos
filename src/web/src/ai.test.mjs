import assert from 'node:assert/strict';
import { afterEach, test } from 'node:test';
import { ConceptError, readLines, streamConcept, tidyName } from './ai.ts';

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
const request = { kind: 'explore', concept: 'Leaf', path: [], onMap: [], offered: [], text: '' };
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
  const events = await collect(streamConcept(request, new AbortController().signal));
  assert.deepEqual(events, [{ type: 'text', chunk: 'Hi' }, { type: 'textComplete' }]);
});

test('an error event, a dropped stream and a bad status all fail with a readable message', async () => {
  const run = () => collect(streamConcept(request, new AbortController().signal));
  answerWith('{"type":"error","message":"Out of credit."}\n');
  await assert.rejects(run, (e) => e instanceof ConceptError && e.message === 'Out of credit.');
  answerWith('{"type":"text","chunk":"Hi"}\n');
  await assert.rejects(run, /dropped/);
  answerWith('', 500);
  await assert.rejects(run, /500/);
});

test('names are tidied', () => assert.equal(tidyName('  black   holes '), 'Black holes'));
