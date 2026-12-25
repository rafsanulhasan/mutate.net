// The store.* mutators. shared/store-mutants.json holds what both engines find: rust/mutate-js-core reads it too.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { analyze, place, RUNTIME_NAME } from '../src/instrument.mjs';

const cases = JSON.parse(readFileSync(new URL('./shared/store-mutants.json', import.meta.url), 'utf8'));
const solid = (text) => text.replace(/\s+/g, '');

for (const { name, file, source, mutants } of cases) {
  test(`finds the mutants of ${name}`, () => {
    const found = analyze(source, file, { enabled: (id) => id.startsWith('store.') }).mutations
      .map((m) => `${m.id}: ${m.originalText} => ${m.replacementText}${m.runsOnce ? ' (once)' : ''}`);
    assert.deepEqual(found.map(solid), mutants.map(solid));
  });
}

/** The constant `result` of a module that runs with the mutant `id` active (the nth one of that id), or none. */
function run(source, id, nth = 0, names = {}) {
  const analysis = analyze(source, 'x.js', { enabled: (m) => m.startsWith('store.') });
  const active = id === undefined ? 0 : analysis.mutations.indexOf(analysis.mutations.filter((m) => m.id === id)[nth]) + 1;
  assert.ok(id === undefined || active > 0, id);
  const code = place(analysis, (m) => analysis.mutations.indexOf(m) + 1).replace(/import .*?;/g, '').replace(/export /g, '');
  globalThis[RUNTIME_NAME] = { active, is(i) { return i === this.active; } };
  return new Function(...Object.keys(names), `${code}\nreturn result;`)(...Object.values(names));
}

test('a reducer that changes the state in place gives the same object back', () => {
  const source = 'const r = (state, action) => { return { ...state, n: action.n, m: 2 }; };\nconst l = (state, action) => { return [...state, action.n]; };\nconst a = { n: 1, k: 3 }, b = [1];\nconst result = [r(a, { n: 5 }), a, l(b, { n: 5 }), b];';
  assert.deepEqual(run(source), [{ n: 5, k: 3, m: 2 }, { n: 1, k: 3 }, [1, 5], [1]]);
  const object = run(source, 'store.reducer.mutate-state', 0);
  assert.equal(object[0], object[1]);
  assert.deepEqual(object[1], { n: 5, k: 3, m: 2 });
  const array = run(source, 'store.reducer.mutate-state', 1);
  assert.equal(array[2], array[3]);
  assert.deepEqual(array[3], [1, 5]);
});

test('a selector without memoization keeps its other members and gives a new object every time', () => {
  const createSelector = (...f) => {
    let last, result;
    const selector = (...a) => {
      const values = f.slice(0, -1).map((g) => g(...a));
      if (!last || values.some((v, i) => v !== last[i])) result = f.at(-1)(...(last = values));
      return result;
    };
    return Object.assign(selector, { resultFunc: f.at(-1) });
  };
  const source = 'import { createSelector } from "reselect";\nconst s = createSelector((s) => s.items, (s, n) => n, (items, n) => items.filter((i) => i > n));\nconst state = { items: [1, 2, 3] };\nconst result = [s(state, 1), s(state, 1), s.resultFunc([5], 1)];';
  const [a, b, c] = run(source, undefined, 0, { createSelector });
  assert.equal(a, b);
  assert.deepEqual([a, c], [[2, 3], [5]]);
  const [d, e, f] = run(source, 'store.selector.no-memo', 0, { createSelector });
  assert.notEqual(d, e);
  assert.deepEqual([d, e, f], [[2, 3], [2, 3], [5]]);
});
