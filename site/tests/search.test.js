import { describe, expect, it } from 'vitest';
import { excerpt, match, search } from '../assets/search.js';

const entry = (heading, page = '', text = '') => ({ page, heading, url: heading, text });
const names = found => found.map(e => e.heading);

describe('match', () => {
  it.each([
    ['Budgets', 'budgets', 3],
    ['Mutant budgets', 'budg', 2],
    ['--max-mutants', 'max', 2],
    ['--max-mutants', '--max', 2],
    ['Submit it', 'mit', 1],
    ['smite the mite', 'mite', 2],
    ['mite smite', 'mite', 2],
    ['übermit', 'mit', 1],
    ['v2x', 'x', 1],
    ['Budgets', 'go', 0],
    ['', 'go', 0],
  ])('%s has %s: %i', (text, word, points) => expect(match(text, word)).toBe(points));
});

describe('search', () => {
  it.each(['', '   '])('finds nothing for "%s"', query => expect(search([entry('a')], query)).toEqual([]));

  it('wants every word, in any case and in any part', () => {
    const entries = [entry('Budgets', 'Running it', 'stop after a time'), entry('Budgets', 'Running it', 'no'), entry('Time', '', '')];
    expect(search(entries, ' TIME  budgets ')).toEqual([entries[0]]);
  });

  it('puts headings before page titles and those before text', () => {
    const entries = [entry('a', 'b', 'java'), entry('c', 'Java', ''), entry('Java', 'd', ''), entry('In Java', 'e', ''), entry('f', 'g', 'the java way')];
    expect(names(search(entries, 'java'))).toEqual(['Java', 'In Java', 'c', 'a', 'f']);
  });

  it('adds up the words and the parts', () => {
    const entries = [entry('one', 'x', 'two'), entry('one', 'two', 'two'), entry('one two', 'x', '')];
    expect(search(entries, 'one two')).toEqual([entries[1], entries[2], entries[0]]);
  });

  it('keeps the order of the documentation when two are as good, and stops at the limit', () => {
    const entries = Array.from({ length: 20 }, (_, i) => entry(`go ${i}`));
    expect(names(search(entries, 'go'))).toEqual(names(entries.slice(0, 12)));
    expect(names(search(entries, 'go', 2))).toEqual(['go 0', 'go 1']);
    expect(names(search([entry('C and C++'), entry('Go')], 'c'))).toEqual(['C and C++']);
  });
});

describe('excerpt', () => {
  const show = pieces => pieces.map(p => (p.hit ? `[${p.text}]` : p.text)).join('');

  it('marks every word found, the longer one where two start together', () => {
    expect(excerpt('Go tests go', 'go test tests')).toEqual([
      { text: 'Go', hit: true }, { text: ' ', hit: false }, { text: 'tests', hit: true }, { text: ' ', hit: false }, { text: 'go', hit: true }]);
  });

  it('shows the start when nothing is found or the text is empty', () => {
    expect(excerpt('abc', 'x')).toEqual([{ text: 'abc', hit: false }]);
    expect(excerpt('', 'x')).toEqual([]);
    expect(excerpt('two words', 'x')).toEqual([{ text: 'two words', hit: false }]);
    expect(excerpt('two words', ' ')).toEqual([{ text: 'two words', hit: false }]);
    expect(excerpt('from mutate.net', '')).toEqual([{ text: 'from mutate.net', hit: false }]);
  });

  it('cuts a long text at its length', () => {
    expect(show(excerpt('a'.repeat(140), 'x'))).toBe('a'.repeat(140));
    expect(show(excerpt('a'.repeat(141), 'x'))).toBe(`${'a'.repeat(140)} …`);
  });

  it('starts at a word shortly before the first hit', () => {
    const before = `${'x'.repeat(8)} `.repeat(5);
    expect(show(excerpt(`${before.slice(0, 40)}hit`, 'hit'))).toBe(`${before.slice(0, 40)}[hit]`);
    expect(show(excerpt(`${before}hit end other`, 'other hit'))).toBe(`… ${before.slice(9)}[hit] end [other]`);
  });

  it('goes by the first place where a word that is there stands', () => {
    const far = 'word '.repeat(12);
    expect(show(excerpt(`${far}hit ${far}hit`, 'absent hit', 40))).toBe('… word word word word word word [hit] word w …');
    expect(show(excerpt(`go ${far}hit`, 'hit go', 10))).toBe('[go] word wo …');
  });

  it('has both signs when it is cut on both sides', () => {
    const text = `${'word '.repeat(20)}hit ${'more '.repeat(40)}`;
    expect(show(excerpt(text, 'hit', 40))).toBe('… word word word word word word [hit] more m …');
  });
});
