// Loaded with --import into every Node.js process of a tap run (process-runner.mjs), before the test file: sets up
// the runtime switch from the environment and writes what it recorded to a file of its own when the process ends.
import { writeFileSync } from 'node:fs';
import path from 'node:path';
import { threadId } from 'node:worker_threads';
import { createRuntime } from './runtime.mjs';

const { MUTATE_ACTIVE_MUTANT, MUTATE_HIT_LIMIT, MUTATE_CAPTURE, MUTATE_REPORTS } = process.env;
if (MUTATE_REPORTS && typeof globalThis.__mutate$?.activate !== 'function') {
  const runtime = createRuntime();
  globalThis.__mutate$ = runtime;
  runtime.activate(Number(MUTATE_ACTIVE_MUTANT) || 0, Number(MUTATE_HIT_LIMIT) || 0);
  runtime.capture = MUTATE_CAPTURE === '1';
  const report = () => {
    if (!runtime.limitReached && runtime.hits.size === 0) return;
    try {
      writeFileSync(path.join(MUTATE_REPORTS, `${process.pid}-${threadId}.json`), JSON.stringify({ limitReached: runtime.limitReached, hits: [...runtime.hits] }));
    } catch {
      // A process that outlives its test run has nobody left to report to.
    }
  };
  // The runner stops the process at the first failure, so the limit is reported at once.
  runtime.onLimit = report;
  process.on('exit', report);
}
