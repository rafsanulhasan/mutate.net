// Tests for the mutate-js analyzer and schemata placement. Run with `npm test` (node:test, no extra packages).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { analyze, place, RUNTIME_NAME } from '../src/instrument.mjs';

const ids = (analysis) => {
  const map = new Map(analysis.mutations.map((m, i) => [m, i + 1]));
  return (m) => map.get(m);
};

/** Evaluates instrumented code with mutant `active` switched on and returns its exports. */
function load(code, active) {
  const analysis = analyze(code, 'x.js');
  const instrumented = place(analysis, ids(analysis));
  globalThis[RUNTIME_NAME] = { active, capture: false, hits: new Set(), is(id) { return id === this.active; } };
  const exports = {};
  // Plain function bodies only: turn `export function` into assignments for the sandbox.
  new Function('exports', instrumented.replace(/export function (\w+)/g, 'exports.$1 = function $1'))(exports);
  return exports;
}

test('finds operator mutants in source order with their text and location', () => {
  const analysis = analyze('export function add(a, b) {\n  return a + b;\n}\n', 'x.js');
  const [first] = analysis.mutations;
  assert.equal(first.id, 'arith.plus-to-minus');
  assert.equal(first.originalText, 'a + b');
  assert.equal(first.replacementText, 'a - b');
  assert.deepEqual([first.location.startLine, first.location.startColumn], [2, 10]);
});

test('keys stay the same when unrelated code moves', () => {
  const before = analyze('export function add(a, b) {\n  return a + b;\n}\n', 'x.js').mutations[0].key;
  const after = analyze('// a comment\n\nconst unrelated = 1;\nexport function add(a, b) {\n  return a + b;\n}\n', 'x.js').mutations[0].key;
  assert.equal(after, before);
});

test('keys differ between files and mutators', () => {
  const a = analyze('export function f(a, b) { return a < b; }', 'a.js').mutations;
  const b = analyze('export function f(a, b) { return a < b; }', 'b.js').mutations;
  assert.notEqual(a[0].key, b[0].key);
  assert.notEqual(a[0].key, a[1].key);
});

test('placed code behaves like the original with no mutant active and like the mutant when one is', () => {
  const code = 'export function add(a, b) {\n  return a + b;\n}\n';
  assert.equal(load(code, 0).add(2, 3), 5);
  assert.equal(load(code, 1).add(2, 3), -1);
});

test('nested mutants each switch on alone', () => {
  const code = 'export function f(a, b, c) {\n  return a * b + c;\n}\n';
  const analysis = analyze(code, 'x.js');
  const plus = analysis.mutations.findIndex((m) => m.id === 'arith.plus-to-minus') + 1;
  const mul = analysis.mutations.findIndex((m) => m.id === 'arith.mul-to-div') + 1;
  assert.equal(load(code, 0).f(2, 3, 4), 10);
  assert.equal(load(code, plus).f(2, 3, 4), 2);
  assert.equal(load(code, mul).f(2, 3, 4), 2 / 3 + 4);
});

test('a mutate-disable-next-line comment suppresses the named mutators only', () => {
  const code = 'export function f(a, b) {\n  // mutate-disable-next-line arith.* -- overflow is tested elsewhere\n  return a + b < 10;\n}\n';
  const { mutations } = analyze(code, 'x.js');
  assert.ok(mutations.filter((m) => m.id.startsWith('arith.')).every((m) => m.suppressed));
  assert.ok(mutations.filter((m) => m.id.startsWith('rel.')).every((m) => !m.suppressed));
});

test('the enabled option drops mutators', () => {
  const { mutations } = analyze('export function f(a) { return a === "x"; }', 'x.js', { enabled: (id) => !id.startsWith('string.') });
  assert.ok(mutations.length > 0);
  assert.ok(mutations.every((m) => !m.id.startsWith('string.')));
});

test('TypeScript syntax parses and type annotations are not mutated', () => {
  const { mutations } = analyze('export const f = (a: number, b: number): boolean => a > b;\n', 'x.ts');
  assert.deepEqual(mutations.map((m) => m.id), ['rel.gt-to-ge', 'rel.gt-to-le']);
});

test('calls to methods named like Object.prototype members are analyzed', () => {
  // The method swap table is looked up by name; toString, valueOf and constructor must not match inherited members.
  const { mutations } = analyze('export const f = (n) => n.toString() + n.valueOf() + n.constructor();\n', 'x.js');
  assert.deepEqual(mutations.map((m) => m.id), ['arith.plus-to-minus', 'arith.plus-to-minus']);
});
