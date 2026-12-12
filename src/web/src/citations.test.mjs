import assert from 'node:assert/strict';
import { test } from 'node:test';
import { citationParts, remarkCitations, safeLink, sourceLabel } from './citations.ts';

test('citations split from the text after punctuation or a space', () => {
  assert.deepEqual(citationParts('Green.[1] Wet,[2][3] and cold [4].'), [
    { text: 'Green.' },
    { number: 1 },
    { text: ' Wet,' },
    { number: 2 },
    { number: 3 },
    { text: ' and cold ' },
    { number: 4 },
    { text: '.' },
  ]);
  assert.deepEqual(citationParts('[1] at the start'), [{ number: 1 }, { text: ' at the start' }]);
});

test('brackets that are not citations stay text', () => {
  for (const text of ['arr[1]', '[1234]', '[a]', '[1, 2]', 'Plain.']) {
    assert.deepEqual(citationParts(text), [{ text }]);
  }
});

test('the plugin makes citations elements, and leaves code alone', () => {
  const tree = {
    type: 'root',
    children: [
      { type: 'paragraph', children: [{ type: 'text', value: 'Green.[' }, { type: 'text', value: '2]' }] },
      { type: 'code', value: 'x = [1]' },
      { type: 'paragraph', children: [{ type: 'inlineCode', value: '[1]' }] },
    ],
  };
  remarkCitations()(tree);
  assert.deepEqual(tree.children[0].children, [
    { type: 'text', value: 'Green.' },
    {
      type: 'citation',
      data: { hName: 'sup', hProperties: { dataCite: '2' } },
      children: [{ type: 'text', value: '2' }],
    },
  ]);
  assert.deepEqual(tree.children[1], { type: 'code', value: 'x = [1]' });
  assert.deepEqual(tree.children[2].children, [{ type: 'inlineCode', value: '[1]' }]);
});

test('only links to English Wikipedia are shown', () => {
  assert.equal(safeLink('https://en.wikipedia.org/w/index.php?oldid=12'), 'https://en.wikipedia.org/w/index.php?oldid=12');
  assert.equal(safeLink('https://en.wikipedia.org.example.com/wiki/X'), null);
  assert.equal(safeLink('http://en.wikipedia.org/wiki/X'), null);
  assert.equal(safeLink('javascript:alert(1)'), null);
});

const passage = (title, number = 1) => ({
  number, title, heading: null, text: 't', articleUrl: '', revisionUrl: '', licence: 'CC BY-SA 4.0',
});
const section = (wikipedia, passages = []) => ({ text: 't', wikipedia, passages });

test('the label says what was really used', () => {
  assert.equal(sourceLabel([section('Off')]), 'Source: Model. Written by AI and not checked against references.');
  assert.equal(
    sourceLabel([section('Cited', [passage('Leaf'), passage('Leaf', 2)]), section('Cited', [passage('Stem')])]),
    'Sources: Wikipedia (2 articles) and Model. Numbered sentences draw on Wikipedia. The rest is AI knowledge, not checked.',
  );
  assert.equal(
    sourceLabel([section('Cited', [passage('Leaf')]), section('Unreachable')]),
    'Sources: Wikipedia (1 article) and Model. Numbered sentences draw on Wikipedia. The rest is AI knowledge, not checked.' +
      " Wikipedia couldn't be reached for part of it.",
  );
  assert.equal(sourceLabel([section('Unreachable')]), "Source: Model. Wikipedia couldn't be reached.");
  assert.equal(
    sourceLabel([section('NothingSuitable')]),
    'Source: Model. Wikipedia had nothing suitable. Written by AI and not checked against references.',
  );
  // Still being written.
  assert.equal(sourceLabel([section(null)]), 'Source: Model. Written by AI and not checked against references.');
});
