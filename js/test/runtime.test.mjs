import { test } from 'node:test';
import assert from 'node:assert/strict';
import { createRuntime, isHitLimitError, HIT_LIMIT_MESSAGE } from '../src/runtime.mjs';

test('with capture on, the switch counts how often each mutant is reached', () => {
  const runtime = createRuntime();
  runtime.capture = true;
  for (let i = 0; i < 5; i++) runtime.is(3);
  runtime.is(7);

  assert.deepEqual(runtime.takeHits(), { ids: [3, 7], counts: [5, 1] });
  assert.deepEqual(runtime.takeHits(), { ids: [], counts: [] });
});

test('only the active mutant is on', () => {
  const runtime = createRuntime();
  runtime.activate(2);

  assert.equal(runtime.is(1), false);
  assert.equal(runtime.is(2), true);
});

test('past its hit limit the active mutant throws, and keeps throwing', () => {
  const runtime = createRuntime();
  runtime.activate(4, 10);
  for (let i = 0; i < 10; i++) assert.equal(runtime.is(4), true);
  // Other mutants do not count against it.
  for (let i = 0; i < 100; i++) runtime.is(5);

  assert.throws(() => runtime.is(4), (error) => isHitLimitError(error));
  assert.equal(runtime.limitReached, true);
  assert.throws(() => runtime.is(4), new RegExp(HIT_LIMIT_MESSAGE.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')));
});

test('activating a mutant resets the count and the flag; a limit of 0 means none', () => {
  const runtime = createRuntime();
  runtime.activate(4, 1);
  runtime.is(4);
  assert.throws(() => runtime.is(4));

  runtime.activate(4, 0);
  for (let i = 0; i < 10_000; i++) runtime.is(4);
  assert.equal(runtime.limitReached, false);
});
