// The runtime switch the instrumented code calls (__mutate$.is(id)), as the Vitest setup file, the Jest runner and
// the test workers install it. The prelude both engines place in every file only makes a plain switch when neither has set one.
//
// With coverage on, it counts how often each mutant is reached. With a mutant active and a hit limit set, it counts
// the active mutant's hits; past the limit it flags the run and throws, so a mutant that makes a loop endless stops
// at once instead of at the runner's time limit. Each later hit throws again, so code that swallows the error cannot
// loop on. The runner reports such a mutant as a timeout.

/** The message of the error thrown past the hit limit; the runner looks for it in test errors. */
export const HIT_LIMIT_MESSAGE = 'mutate.net: the active mutant\'s code ran more often than its hit limit allows (likely an endless loop).';

/** `limitMessage` is a parameter so the function's source can run on its own in a browser page (karma-client.mjs). */
export function createRuntime(limitMessage = HIT_LIMIT_MESSAGE) {
  const s = {
    active: 0,
    capture: false,
    /** Mutant id -> times reached since the last reset, while capture is on. */
    hits: new Map(),
    hitLimit: 0,
    hitCount: 0,
    limitReached: false,
    /** Called once when the limit is reached, for a process that may be killed before it can report. */
    onLimit: undefined,
    is(id) {
      if (s.capture) s.hits.set(id, (s.hits.get(id) ?? 0) + 1);
      if (id !== s.active) return false;
      if (s.hitLimit !== 0 && ++s.hitCount > s.hitLimit) {
        const first = !s.limitReached;
        s.limitReached = true;
        if (first) s.onLimit?.();
        throw new Error(limitMessage);
      }

      return true;
    },
    /** Switches to a mutant (0: none) with a fresh hit count and the given limit (0: none). */
    activate(id, hitLimit = 0) {
      s.active = id;
      s.hitLimit = hitLimit > 0 ? hitLimit : 0;
      s.hitCount = 0;
      s.limitReached = false;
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
