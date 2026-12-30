// Loaded by Vitest in every worker before each test file (added to setupFiles by the mutate.net runner). It takes
// the active mutant, its hit limit and the coverage switch from the runner, and reports which mutants each test
// reached (and how often), or that the hit limit was reached, through the test's meta, which Vitest sends back to
// the runner's reporter.
import { afterEach, beforeAll, inject } from 'vitest';
import { createRuntime } from './runtime.mjs';

if (typeof globalThis.__mutate$?.activate !== 'function') globalThis.__mutate$ = createRuntime();
const state = globalThis.__mutate$;

// Before the test file is imported, so module-level code already sees the mutant.
state.activate(inject('mutateActive') ?? 0, inject('mutateHitLimit') ?? 0, inject('mutateWatch') ?? {});
state.capture = inject('mutateCapture') ?? false;
state.hits = new Map();

// Vitest 5 passes fixtures first (they must be destructured) and the suite second.
beforeAll(({}, suite) => {
  // Hits while the test file and the code it imports were loading: not attributable to one test.
  const file = suite?.file ?? suite;
  if (state.capture) {
    const { ids, counts } = state.takeHits();
    if (file?.meta) {
      file.meta.mutateStaticHits = ids;
      file.meta.mutateStaticHitCounts = counts;
    }
  }

  if (state.limitReached && file?.meta) file.meta.mutateHitLimit = state.loopStopped ? 'loop' : 'hits';
});

afterEach(({ task }) => {
  if (state.capture) {
    const { ids, counts } = state.takeHits();
    task.meta.mutateHits = ids;
    task.meta.mutateHitCounts = counts;
  }

  if (state.limitReached) task.meta.mutateHitLimit = state.loopStopped ? 'loop' : 'hits';
});
