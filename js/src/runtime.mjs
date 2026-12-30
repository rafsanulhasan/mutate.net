// The runtime switch the instrumented code calls (__mutate$.is(id)), as the Vitest setup file, the Jest runner and
// the test workers install it. The prelude both engines place in every file only makes a plain switch when neither has set one.
//
// With coverage on, it counts how often each mutant is reached. With a mutant active and a hit limit set, it counts
// the active mutant's hits; past the limit it flags the run and throws, so a mutant that makes a loop endless stops
// at once instead of at the runner's time limit. Each later hit throws again, so code that swallows the error cannot
// loop on. The runner reports such a mutant as a timeout.
//
// Two more things come from the runner in `watch`:
//   loopLimits, after   how often each mutant's place may be passed, whichever mutant is active. A mutant can make a loop
//                       endless that has only other mutants' places in it. They count from `after` ms on, when the tests
//                       should have ended, so that other runs do not pay for it.
//   patience            for a second look at a mutant that a limit stopped: past a tenth of its raised hit limit, or past a loop
//                       limit, the loop has this many ms more to end. The process then stays warm, which it would not when the
//                       runner's time limit had to stop it.

/** The message of the error thrown past the hit limit; the runner looks for it in test errors. */
export const HIT_LIMIT_MESSAGE = 'mutate.net: the active mutant\'s code ran more often than its hit limit allows (likely an endless loop).';

/** `limitMessage` is a parameter so the function's source can run on its own in a browser page (karma-client.mjs). */
export function createRuntime(limitMessage = HIT_LIMIT_MESSAGE) {
  // Taken now: fake timers in the tests replace it later.
  const clock = globalThis.performance;
  const read = clock.now;
  const now = () => read.call(clock);
  let softLimit = 0;
  let patience = 0;
  let deadline = 0;
  let loopLimits;
  let countFrom = 0;
  let calls = 0;
  let counts;

  /** True once the loop has had its time to end. */
  const outOfPatience = () => {
    if (patience === 0) return true;
    if (deadline === 0) deadline = now() + patience;
    // Asking for the time costs more than a pass of most loops.
    return s.limitReached || ((++calls & 255) === 0 && now() > deadline);
  };
  const stop = () => {
    const first = !s.limitReached;
    s.limitReached = true;
    if (first) s.onLimit?.();
    throw new Error(limitMessage);
  };
  const watch = (id) => {
    if (counts === undefined) {
      if ((++calls & 1023) !== 0 || now() < countFrom) return;
      counts = new Float64Array(loopLimits.length);
    }

    if (++counts[id] > loopLimits[id] && outOfPatience()) {
      if (!s.limitReached) s.loopStopped = true;
      stop();
    }
  };

  const s = {
    active: 0,
    capture: false,
    /** Mutant id -> times reached since the last reset, while capture is on. */
    hits: new Map(),
    hitLimit: 0,
    hitCount: 0,
    limitReached: false,
    /** True when it was the count of another place than the active mutant's that stopped the run. */
    loopStopped: false,
    /** Called once when the limit is reached, for a process that may be killed before it can report. */
    onLimit: undefined,
    is(id) {
      if (s.capture) s.hits.set(id, (s.hits.get(id) ?? 0) + 1);
      if (loopLimits !== undefined && id !== s.active) watch(id);
      if (id !== s.active) return false;
      if (s.hitLimit !== 0 && ++s.hitCount > softLimit && (s.hitCount > s.hitLimit || outOfPatience())) stop();
      return true;
    },
    /** Switches to a mutant (0: none) with a fresh hit count and the given limit (0: none). */
    activate(id, hitLimit = 0, options = {}) {
      s.active = id;
      s.hitLimit = hitLimit > 0 ? hitLimit : 0;
      s.hitCount = 0;
      s.limitReached = false;
      s.loopStopped = false;
      patience = options.patience ?? 0;
      softLimit = patience > 0 ? s.hitLimit / 10 : s.hitLimit;
      deadline = 0;
      loopLimits = options.loopLimits;
      countFrom = loopLimits === undefined ? 0 : now() + (options.after ?? 0);
      calls = 0;
      counts = undefined;
    },
    /** The hits recorded since the last call, as parallel id and count arrays, and clears them. */
    takeHits() {
      const ids = [...s.hits.keys()];
      const counts = [...s.hits.values()];
      s.hits = new Map();
      return { ids, counts };
    },
  };
  return s;
}

/** True when an error (or its message) is the one the hit limit throws. */
export function isHitLimitError(error) {
  const message = typeof error === 'string' ? error : error?.message;
  return typeof message === 'string' && message.includes(HIT_LIMIT_MESSAGE);
}
