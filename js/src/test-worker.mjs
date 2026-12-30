// The process worker-runner.mjs keeps warm: it runs in the instrumented copy of the project, loads the project's
// tests with its own Mocha, Jasmine, Cucumber or Karma, and answers over IPC:
//
//   { cmd: 'load', runner, config, mutant, hitLimit, watch }  -> { loaded } | { nodeArgs } | { loadError, hitLimit }
//   { cmd: 'coverage' }                                -> { tests, staticHits, staticHitCounts, errors }
//   { cmd: 'run', mutant, tests, hitLimit, watch }     -> { killedBy, ran, hitLimit }
//
// An adapter's load({ config, runtime }) returns { nodeArgs } to be started again with those Node.js options, or
// { run({ ids, bail, recorder, ... }), stop() }: run runs the tests with these ids (all when null).
import { createRuntime } from './runtime.mjs';
import { Recorder } from './recorder.mjs';
import * as mocha from './mocha-adapter.mjs';
import * as jasmine from './jasmine-adapter.mjs';
import * as cucumber from './cucumber-adapter.mjs';
import * as karma from './karma-adapter.mjs';

const adapters = { mocha, jasmine, cucumber, karma };
const runtime = createRuntime();
globalThis.__mutate$ = runtime;
let adapter = null;
/** Reached while the test files and the code they import loaded. */
let staticHits = new Map();
/** Test id -> its groups, from every run so far: a failed hook keeps the tests it serves from starting. */
const groupsOf = new Map();

function remember(recorder) {
  for (const test of recorder.tests.values()) groupsOf.set(test.id, test.groups);
}

/** A test's failure kills with its own id; a shared hook's with a requested test of its group. */
function killer(failure, ids) {
  if (failure.id !== undefined) return failure.id;
  const inGroup = (id) => groupsOf.get(id)?.includes(failure.group);
  return ids.find(inGroup) ?? ids[0] ?? failure.message;
}

async function load({ runner, config, mutant, hitLimit, watch }) {
  runtime.activate(mutant, hitLimit, watch);
  runtime.capture = mutant === 0;
  try {
    const loaded = await adapters[runner].load({ config, runtime });
    if (loaded.nodeArgs) return { nodeArgs: loaded.nodeArgs };
    adapter = loaded;
  } catch (error) {
    if (mutant === 0) throw error;
    return { loadError: String(error?.message ?? error), hitLimit: runtime.limitReached, loopStopped: runtime.loopStopped };
  }

  staticHits = runtime.hits;
  runtime.hits = new Map();
  runtime.capture = false;
  return { loaded: true };
}

async function coverage() {
  runtime.activate(0);
  runtime.hits = new Map();
  runtime.capture = true;
  const recorder = new Recorder(runtime);
  const page = await adapter.run({ ids: null, bail: false, capture: true, mutant: 0, hitLimit: 0, recorder });
  runtime.capture = false;
  remember(recorder);
  if (recorder.tests.size === 0 && recorder.failures.length === 0) throw new Error('The test run found no tests.');
  const fixed = page?.staticHits ?? staticHits;
  const ids = [...fixed.keys()].sort((a, b) => a - b);
  return {
    tests: recorder.results(),
    staticHits: ids,
    staticHitCounts: ids.map((id) => fixed.get(id)),
    errors: recorder.failures.filter((f) => f.id === undefined).map((f) => f.message),
  };
}

async function run({ mutant, tests, hitLimit, watch }) {
  // A worker started for this mutant already counted hits while it loaded; the limit covers the tests alone.
  runtime.activate(mutant, hitLimit, watch);
  runtime.capture = false;
  const recorder = new Recorder(runtime);
  const page = await adapter.run({ ids: new Set(tests), bail: true, capture: false, mutant, hitLimit, recorder });
  const limitReached = runtime.limitReached || page?.limitReached === true;
  const { loopStopped } = runtime;
  runtime.activate(0);
  remember(recorder);
  const failure = recorder.failures[0];
  return {
    killedBy: failure ? killer(failure, tests) : null,
    ran: tests.filter((id) => recorder.tests.has(id)).length || (failure ? 1 : 0),
    hitLimit: limitReached,
    ...(loopStopped && { loopStopped }),
  };
}

const commands = { load, coverage, run };
process.on('message', async (request) => {
  let answer;
  try {
    answer = await commands[request.cmd](request);
  } catch (error) {
    answer = { error: String(error?.stack ?? error) };
  }

  process.send(answer);
});
// The runner let go of this process, or is gone. Karma closes its browser first.
process.on('disconnect', () => {
  const end = () => process.kill(process.pid, 'SIGKILL');
  setTimeout(end, 3000);
  Promise.resolve(adapter?.stop?.()).then(end, end);
});
