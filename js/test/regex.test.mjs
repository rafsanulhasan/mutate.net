// Tests for the regex pattern mutators (src/regex.mjs). The Rust engine has the same cases in src/regex.rs.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { mutatePattern, quoteString } from '../src/regex.mjs';
import { analyze, place, RUNTIME_NAME } from '../src/instrument.mjs';

const mutate = (pattern, flags = '', literal = true) => mutatePattern(pattern, flags, literal).map((m) => `${m.id}:${m.pattern}`);

test('anchors and quantifiers are mutated', () => {
  assert.deepEqual(mutate('^ab+c$'), [
    'regex.anchor-removal:ab+c$', 'regex.quantifier-removal:^abc$', 'regex.quantifier-to-lazy:^ab+?c$',
    'regex.quantifier-quantity:^ab{0,}c$', 'regex.quantifier-quantity:^ab{2,}c$', 'regex.anchor-removal:^ab+c',
  ]);
});

test('bounded quantifiers move each bound', () => {
  assert.deepEqual(mutate('a{2,3}').map((m) => m.slice(m.indexOf(':') + 1)), ['a', 'a{2,3}?', 'a{1,3}', 'a{3,3}', 'a{2,2}', 'a{2,4}']);
});

test('character classes and shorthands are mutated', () => {
  const mutations = mutate('[a-c\\d]');
  for (const expected of [
    'regex.class-negation:[^a-c\\d]', 'regex.class-child-removal:[\\d]', 'regex.class-child-removal:[a-c]',
    'regex.class-to-any:[\\w\\W]', 'regex.class-range:[b-c\\d]', 'regex.class-range:[a-b\\d]',
    'regex.shorthand-negation:[a-c\\D]', 'regex.shorthand-nullification:[a-cd]',
  ]) {
    assert.ok(mutations.includes(expected), expected);
  }

  assert.ok(mutate('\\d').includes('regex.shorthand-to-any:[\\d\\D]'));
});

test('groups, lookarounds and unicode properties are mutated', () => {
  const mutations = mutate('(a)(?=b)(?<!c)\\p{L}', 'u');
  assert.ok(mutations.includes('regex.group-to-noncapturing:(?:a)(?=b)(?<!c)\\p{L}'));
  assert.ok(mutations.includes('regex.lookaround-negation:(a)(?!b)(?<!c)\\p{L}'));
  assert.ok(mutations.includes('regex.lookaround-negation:(a)(?=b)(?<=c)\\p{L}'));
  assert.ok(mutations.includes('regex.unicode-negation:(a)(?=b)(?<!c)\\P{L}'));
  // Without u or v, \p is the letter p.
  assert.ok(!mutate('\\p{L}').some((m) => m.startsWith('regex.unicode-negation')));
});

test('mutations that are not a valid regex with the same flags are dropped', () => {
  // With u, \1 must refer to a group.
  assert.ok(!mutate('(a)\\1', 'u').includes('regex.group-to-noncapturing:(?:a)\\1'));
  // A literal cannot be empty (it would be a comment); a string pattern can.
  assert.deepEqual(mutate('^'), []);
  assert.deepEqual(mutate('^', '', false), ['regex.anchor-removal:']);
});

test('patterns the parser does not follow are left alone', () => {
  assert.deepEqual(mutate('[a-z&&[^aeiou]]', 'v'), []);
  assert.deepEqual(mutate('(?<n>a)|(?<n>b)'), []);
  assert.deepEqual(mutate('a(', ''), []);
});

test('string patterns are quoted with the original quote', () => {
  assert.equal(quoteString("a\\d'\n", "'"), "'a\\\\d\\'\\n'");
});

test('regex literals and RegExp string patterns are mutated, other strings are not', () => {
  const code = 'const a = /^a+$/g;\nconst b = new RegExp("\\\\d+", "y");\nconst c = RegExp(\'x?\');\nconst d = new RegExp("a", f);\nconst e = other("a+");\n';
  const lines = (id) => analyze(code, 'x.js').mutations.filter((m) => m.id.startsWith(id)).map((m) => `${m.location.startLine}:${m.replacementText}`);
  assert.deepEqual(lines('regex.quantifier-removal'), ['1:/^a$/g', '2:"\\\\d"', "3:'x'"]);
  assert.deepEqual(lines('regex.shorthand-negation'), ['2:"\\\\D+"']);
});

test('a placed regex mutant changes what the code matches', () => {
  const code = 'export function f(s) {\n  return /^\\d+$/.test(s);\n}\n';
  const analysis = analyze(code, 'x.js');
  const ids = new Map(analysis.mutations.map((m, i) => [m, i + 1]));
  const instrumented = place(analysis, (m) => ids.get(m));
  const run = (active, input) => {
    globalThis[RUNTIME_NAME] = { active, capture: false, hits: new Set(), is(id) { return id === this.active; } };
    const exports = {};
    new Function('exports', instrumented.replace(/export function (\w+)/g, 'exports.$1 = function $1'))(exports);
    return exports.f(input);
  };
  const anchor = analysis.mutations.findIndex((m) => m.id === 'regex.anchor-removal') + 1;
  assert.equal(run(0, 'a1'), false);
  assert.equal(run(anchor, 'a1'), true);
});
