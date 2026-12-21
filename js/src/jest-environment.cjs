// The test environment mutate.net puts in place of the project's own while Jest runs in band inside the
// mutate-js process. It extends the project's environment (node, jsdom, or a custom one), shares the runtime
// switch with the instrumented code, records which mutants each test reaches, and skips the rest of a run once a
// test has failed. State lives on the outer realm's globalThis, set up by jest-runner.mjs.
'use strict';

const state = globalThis[Symbol.for('mutate-net')];
if (!state) {
  throw new Error('The mutate.net Jest environment only runs inside mutate-js.');
}

function load(modulePath) {
  const loaded = require(modulePath);
  return loaded.TestEnvironment ?? loaded.default ?? loaded;
}

const Base = load(state.baseEnvironment);

// Test ids are the test file's path and the test's full name, joined by a character neither can contain.
const SEPARATOR = '\u001f';

function namePath(test) {
  const names = [];
  for (let block = test; block && block.name !== 'ROOT_DESCRIBE_BLOCK'; block = block.parent) names.unshift(block.name);
  return names.join(' ');
}

function addStatic(hits) {
  for (const [id, count] of hits) state.staticHits.set(id, (state.staticHits.get(id) ?? 0) + count);
}

class MutateEnvironment extends Base {
  constructor(config, context) {
    super(config, context);
    this.mutateTestPath = context.testPath;
    this.mutateStarted = false;
  }

  async setup() {
    await super.setup();
    // The instrumented code reads this through globalThis inside the test's context.
    this.global.__mutate$ = state.runtime;
  }

  async handleTestEvent(event, circusState) {
    const runtime = state.runtime;
    switch (event.name) {
      case 'test_start':
        if (!this.mutateStarted) {
          // Reached while the test file and the code it imports loaded, or in beforeAll hooks.
          this.mutateStarted = true;
          addStatic(runtime.hits);
        }

        runtime.hits = new Map();
        if (state.stopped) event.test.mode = 'skip';
        break;
      case 'test_done': {
        const failed = event.test.errors.length > 0;
        if (failed && state.stopOnFailure) state.stopped = true;
        const { ids, counts } = runtime.takeHits();
        state.onTest({
          id: this.mutateTestPath + SEPARATOR + namePath(event.test),
          name: namePath(event.test),
          file: this.mutateTestPath,
          state: failed ? 'failed' : 'passed',
          duration: event.test.duration ?? 0,
          hits: ids,
          hitCounts: counts,
        });
        break;
      }
      case 'run_finish':
        addStatic(runtime.hits);
        runtime.hits = new Map();
        break;
      default:
        break;
    }

    if (typeof super.handleTestEvent === 'function') await super.handleTestEvent(event, circusState);
  }
}

module.exports = MutateEnvironment;
module.exports.TestEnvironment = MutateEnvironment;
