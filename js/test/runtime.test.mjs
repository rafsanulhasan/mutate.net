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

/** Passes places until one throws; the number of passes, or -1 when none did. */
function passesUntilStopped(runtime, id, most) {
  for (let i = 1; i <= most; i++) {
    try {
      runtime.is(id);
    } catch (error) {
      assert.ok(isHitLimitError(error));
      return i;
    }
  }

  return -1;
}

test('a loop with only the places of other mutants in it stops at its loop limit', () => {
  const runtime = createRuntime();
  runtime.activate(1, 5, { loopLimits: [0, 5, 20_000] });

  const passes = passesUntilStopped(runtime, 2, 1_000_000);
  assert.ok(passes > 20_000 && passes < 25_000, `${passes}`);
  assert.deepEqual([runtime.limitReached, runtime.loopStopped], [true, true]);
  assert.throws(() => runtime.is(2));

  runtime.activate(1, 5);
  assert.equal(passesUntilStopped(runtime, 2, 100_000), -1);
  assert.deepEqual([runtime.limitReached, runtime.loopStopped], [false, false]);
});

test('the places of other mutants count only after the time the tests should take', () => {
  const runtime = createRuntime();
  runtime.activate(1, 5, { after: 60_000, loopLimits: [0, 5, 10] });
  assert.equal(passesUntilStopped(runtime, 2, 100_000), -1);
});

test('with patience a loop past a tenth of its limit gets that much time, and no more', () => {
  const runtime = createRuntime();
  const started = performance.now();
  runtime.activate(1, 2 ** 31 - 1, { patience: 100 });
  // Short of a tenth, no clock runs.
  assert.equal(passesUntilStopped(runtime, 1, 1_000), -1);
  runtime.activate(1, 1_000, { patience: 60_000 });
  assert.equal(passesUntilStopped(runtime, 1, 100_000), 1_001);
  runtime.activate(1, 1_000_000_000, { patience: 50 });
  runtime.hitCount = 100_000_000;
  assert.ok(passesUntilStopped(runtime, 1, 100_000_000) > 0);
  assert.ok(performance.now() - started >= 50);
  assert.deepEqual([runtime.limitReached, runtime.loopStopped], [true, false]);

  runtime.activate(1, 5, { patience: 50, loopLimits: [0, 5, 10] });
  assert.ok(passesUntilStopped(runtime, 2, 100_000_000) > 0);
  assert.equal(runtime.loopStopped, true);
});

test('fake timers in the tests do not stop the clock of a second look', () => {
  const runtime = createRuntime();
  const { now } = performance;
  performance.now = () => 0;
  try {
    runtime.activate(1, 1_000_000_000, { patience: 20 });
    runtime.hitCount = 100_000_000;
    assert.ok(passesUntilStopped(runtime, 1, 100_000_000) > 0);
  } finally {
    performance.now = now;
  }
});
