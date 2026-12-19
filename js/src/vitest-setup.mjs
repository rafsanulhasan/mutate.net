// Loaded by Vitest in every worker before each test file (added to setupFiles by the mutate.net runner). It takes
// the active mutant and the coverage switch from the runner, and reports which mutants each test reached through
// the test's meta, which Vitest sends back to the runner's reporter.
import { afterEach, beforeAll, inject } from 'vitest';

const state = (globalThis.__mutate$ ??= {
  active: 0,
  capture: false,
  hits: new Set(),
  is(id) {
    if (state.capture) state.hits.add(id);
    return id === state.active;
  },
});

// Before the test file is imported, so module-level code already sees the mutant.
state.active = inject('mutateActive') ?? 0;
state.capture = inject('mutateCapture') ?? false;
state.hits = new Set();

// Vitest 5 passes fixtures first (they must be destructured) and the suite second.
beforeAll(({}, suite) => {
  // Hits while the test file and the code it imports were loading: not attributable to one test.
  if (state.capture) {
    const file = suite?.file ?? suite;
    if (file?.meta) file.meta.mutateStaticHits = [...state.hits];
    state.hits = new Set();
  }
});

afterEach(({ task }) => {
  if (state.capture) {
    task.meta.mutateHits = [...state.hits];
    state.hits = new Set();
  }
});
