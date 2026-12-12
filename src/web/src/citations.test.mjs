import assert from 'node:assert/strict';
import { test } from 'node:test';
import {
  citationParts, citedArticles, closestPart, numberOffsets, readableUrl, remarkCitations, safeLink, sourceLabel,
  writtenLabel,
} from './citations.ts';

test('a text says when it was written, and when it last gained some on a later day', () => {
  const at = (writtenAt) => ({ text: '', writtenAt, wikipedia: 'Off', passages: [] });
  assert.equal(writtenLabel([at(null)]), null);
  assert.equal(writtenLabel([at('2026-03-03T12:00:00Z'), at('2026-03-03T12:05:00Z'), at(null)]), 'Written on March 3, 2026.');
  assert.equal(
    writtenLabel([at('2026-03-03T12:00:00Z'), at('2026-12-12T12:00:00Z')]),
    'Written on March 3, 2026, and last added to on December 12, 2026.',
  );
});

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

test('numbers run on from one Section to the next', () => {
  assert.deepEqual(
    numberOffsets([section('Cited', [passage('Leaf', 2), passage('Leaf', 5)]), section('Off'), section('Cited', [passage('Stem', 1)])]),
    [0, 5, 5],
  );
});

test('Sources are listed by article, and a Passage cited by two Sections once', () => {
  const from = (title, number, text) => ({ ...passage(title, number), text, articleUrl: `https://en.wikipedia.org/wiki/${title}` });
  const articles = citedArticles([
    section('Cited', [from('Leaf', 1, 'a'), from('Stem', 2, 'b')]),
    section('Cited', [from('Leaf', 1, 'c'), from('Leaf', 2, 'a')]),
  ]);
  assert.deepEqual(
    articles.map((a) => [a.title, a.url, a.passages.map((p) => [p.numbers, p.passage.text])]),
    [
      ['Leaf', 'https://en.wikipedia.org/wiki/Leaf', [[[1, 4], 'a'], [[3], 'c']]],
      ['Stem', 'https://en.wikipedia.org/wiki/Stem', [[[2], 'b']]],
    ],
  );
  assert.equal(citedArticles([section('Cited', [{ ...passage('Leaf'), articleUrl: 'javascript:alert(1)' }])])[0].url, null);
});

test('a note shows the part of a Passage closest to the sentence citing it', () => {
  const festivals = 'The calendar had many festivals' + ', and more'.repeat(30) + '.';
  const text = `Priests read omens. Magistrates built temples to fulfil a vow. ${festivals}`;
  assert.deepEqual(closestPart(text, 'A magistrate might vow to build a temple.'), {
    text: 'Magistrates built temples to fulfil a vow.', cutBefore: true, cutAfter: true,
  });
  // Nothing in common: start from the beginning.
  assert.deepEqual(closestPart(text, 'Zinc'), { text: 'Priests read omens.', cutBefore: false, cutAfter: true });
  // Short enough to show whole.
  assert.deepEqual(closestPart('Only this. And that.', 'that'), { text: 'Only this. And that.', cutBefore: false, cutAfter: false });
});

test('addresses are readable, even when badly encoded', () => {
  assert.equal(readableUrl('https://en.wikipedia.org/wiki/Caf%C3%A9'), 'en.wikipedia.org/wiki/Café');
  assert.equal(readableUrl('https://en.wikipedia.org/wiki/%E0%A4'), 'en.wikipedia.org/wiki/%E0%A4');
});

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
  assert.equal(sourceLabel([section('TooSlow'), section('TooSlow')]), 'Source: Model. Wikipedia took too long to answer.');
  assert.equal(sourceLabel([section('Limited')]), 'Source: Model. Wikipedia asked the app to slow down.');
  assert.equal(
    sourceLabel([section('NothingSuitable')]),
    'Source: Model. Wikipedia had nothing suitable. Written by AI and not checked against references.',
  );
  // Still being written.
  assert.equal(sourceLabel([section(null)]), 'Source: Model. Written by AI and not checked against references.');
});
