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
  const first = analysis.mutations.find((m) => m.id !== 'block.removal');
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
  const plus = analyze(code, 'x.js').mutations.findIndex((m) => m.id === 'arith.plus-to-minus') + 1;
  assert.equal(load(code, 0).add(2, 3), 5);
  assert.equal(load(code, plus).add(2, 3), -1);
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
  assert.deepEqual(mutations.map((m) => m.id), ['rel.gt-to-ge', 'rel.gt-to-le', 'cond.to-true', 'cond.to-false', 'arrow.to-undefined']);
});

test('calls to methods named like Object.prototype members are analyzed', () => {
  // The method swap table is looked up by name; toString, valueOf and constructor must not match inherited members.
  const { mutations } = analyze('export const f = (n) => n.toString() + n.valueOf() + n.constructor();\n', 'x.js');
  assert.deepEqual(mutations.map((m) => m.id).filter((id) => id !== 'arrow.to-undefined'), ['arith.plus-to-minus', 'arith.plus-to-minus']);
});

/** Runs `name` from `code` with the first mutant of `mutatorId` (on the given line, if any) active. */
function callWith(code, mutatorId, name, args, line) {
  const analysis = analyze(code, 'x.js');
  const index = analysis.mutations.findIndex((m) => m.id === mutatorId && (line === undefined || m.location.startLine === line));
  assert.ok(index >= 0, `no ${mutatorId} mutant`);
  return load(code, index + 1)[name](...args);
}

test('function, if and loop bodies are emptied', () => {
  const code = 'export function f(a) {\n  let n = 0;\n  if (a > 0) {\n    n += a;\n    n *= 2;\n  }\n  return n;\n}\n';
  assert.equal(load(code, 0).f(3), 6);
  assert.equal(callWith(code, 'block.removal', 'f', [3], 1), undefined);
  assert.equal(callWith(code, 'block.removal', 'f', [3], 3), 0);
});

test('try, catch and finally bodies are emptied and stay blocks', () => {
  const code = 'export function f(log) {\n  try {\n    log.push(1);\n  } catch (e) {\n    log.push(2);\n  } finally {\n    log.push(3);\n  }\n  return log;\n}\n';
  assert.deepEqual(load(code, 0).f([]), [1, 3]);
  assert.deepEqual(callWith(code, 'block.removal', 'f', [[]], 2), [3]);
  assert.deepEqual(callWith(code, 'block.removal', 'f', [[]], 6), [1]);
});

test('a body of one removable statement is removed as a block, not twice', () => {
  const ids = analyze('export function f(a) { if (a) { g(); } h(); }', 'x.js').mutations.map((m) => m.id);
  assert.equal(ids.filter((id) => id === 'block.removal').length, 2); // the function body and the if body
  assert.equal(ids.filter((id) => id === 'statement.call-removal').length, 1); // h() only
});

test('comparisons and logical expressions outside conditions become true and false', () => {
  const code = 'export function f(a, b) { return a === b && a > 0; }';
  const { mutations } = analyze(code, 'x.js');
  assert.equal(mutations.filter((m) => m.id === 'cond.to-true').length, 3);
  assert.equal(callWith(code, 'cond.to-true', 'f', [1, 2]), true);
});

test('assignments, increments and jumps can be removed', () => {
  const code = 'export function f(xs) {\n  let n = 0;\n  for (const x of xs) {\n    if (x < 0) {\n      continue;\n    }\n    n++;\n  }\n  if (n > 2) throw new Error("many");\n  return n;\n}\n';
  assert.equal(load(code, 0).f([1, -1, 2]), 2);
  assert.equal(callWith(code, 'block.removal', 'f', [[1, -1]], 4), 2);
  assert.equal(callWith(code, 'statement.expression-removal', 'f', [[1, -1, 2]], 7), 0);
  assert.equal(callWith(code, 'statement.jump-removal', 'f', [[1, 2, 3, 4]], 9), 4);
});

test('objects, arrays, optional chains, arrow bodies, unary plus and receivers are mutated', () => {
  const code = [
    'export function o() { return { a: 1 }; }',
    'export function e() { return []; }',
    'export function c(x) { return x?.a?.b; }',
    'export function u(s) { return +s; }',
    'export function s(xs) { return xs.slice(1); }',
    'export function r() { const g = () => 5; return g(); }',
  ].join('\n');
  assert.deepEqual(callWith(code, 'object.to-empty', 'o', []), {});
  assert.deepEqual(callWith(code, 'array.empty-to-filled', 'e', []), ['mutate.net']);
  assert.throws(() => callWith(code, 'optional.removal', 'c', [undefined]), TypeError);
  assert.equal(load(code, 0).c(undefined), undefined);
  assert.equal(callWith(code, 'unary.plus-to-minus', 'u', ['3']), -3);
  assert.deepEqual(callWith(code, 'method.removal', 's', [[1, 2]]), [1, 2]);
  assert.equal(callWith(code, 'arrow.to-undefined', 'r', []), undefined);
  assert.equal(analyze(code, 'x.js').mutations.filter((m) => m.id === 'optional.removal').length, 2);
});

test('keeps a constructor body that sets fields after super()', () => {
  const kept = (code) => !analyze(code, 'x.ts').mutations.some((m) => m.id === 'block.removal');
  assert.ok(kept('class A extends B { constructor(readonly n) { super(); } }'));
  assert.ok(kept('class A extends B { constructor(private n) { super(); f(); } }'));
  assert.ok(kept('class A extends B { n = f; constructor() { super(); } }'));
  assert.ok(!kept('class A extends B { static n = f; m; constructor() { super(); } }'));
  assert.ok(!kept('class A { n = f; constructor(readonly o) { f(); } }'));
  assert.ok(!kept('class A extends B { n = f; m() { f(); } }'));
});
