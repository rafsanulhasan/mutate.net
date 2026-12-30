// Jest has no API to run tests again in a warm instance, so each request calls Jest's runCLI in band, inside this
// process. That keeps one process per mutant slot (and the disk transform cache warm), and lets the environment
// and transformer below share state with this module through the outer realm's globalThis:
//
//   - jest-transformer.cjs wraps each of the project's transformers and serves instrumented code;
//   - jest-environment.cjs extends the project's test environment, switches the active mutant, records per-test
//     coverage, and skips the rest of a run after the first failure.
import path from 'node:path';
import { createHash } from 'node:crypto';
import { createRequire } from 'node:module';
import { analyzeProject, findFiles, instrumentFile } from './project.mjs';
import { createRuntime } from './runtime.mjs';

const escape = (text) => text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
// Test ids are the test file's path and the test's full name, joined by a character neither can contain.
const SEPARATOR = '\u001f';
const fileOf = (id) => id.slice(0, id.indexOf(SEPARATOR));
const nameOf = (id) => id.slice(id.indexOf(SEPARATOR) + 1);

export async function startJestRunner({ root, mutate = [], excludeMutators = [], environmentFile, transformerFile, project = analyzeProject(root, findFiles(root, mutate), { excludeMutators }) }) {
  // Use the project's own Jest, so its version and configuration apply.
  const requireFromProject = createRequire(path.join(root, 'package.json'));
  const jestPath = requireFromProject.resolve('jest');
  const jest = requireFromProject(jestPath);
  const { readConfig } = createRequire(jestPath)('jest-config');

  const { projectConfig } = await readConfig({ $0: 'mutate-js', _: [] }, root);

  const runtime = createRuntime();
  const state = {
    runtime,
    baseEnvironment: projectConfig.testEnvironment,
    // Mutant id -> times reached outside any test.
    staticHits: new Map(),
    stopOnFailure: false,
    stopped: false,
    onTest: () => {},
    instrument: (file) => instrumentFile(project, file),
    // Numbering runs across files, so a file's instrumented code depends on every file's mutants.
    salt: createHash('sha256').update(project.salt ?? JSON.stringify(project.mutants.map((m) => [m.id, m.key, m.status]))).digest('hex'),
  };
  globalThis[Symbol.for('mutate-net')] = state;

  const transform = {};
  for (const [pattern, modulePath, options] of projectConfig.transform) {
    transform[pattern] = [transformerFile, { base: modulePath, baseOptions: options ?? {} }];
  }

  const baseArgv = {
    $0: 'mutate-js',
    _: [],
    runInBand: true,
    watch: false,
    watchman: false,
    ci: true,
    silent: true,
    coverage: false,
    testLocationInResults: true,
    testEnvironment: environmentFile,
    transform: JSON.stringify(transform),
    reporters: [],
  };

  async function run({ active, capture, stopOnFailure, files: testFiles, names, hitLimit = 0, watch }) {
    runtime.activate(active, hitLimit, watch);
    runtime.capture = capture;
    runtime.hits = new Map();
    state.staticHits = new Map();
    state.stopOnFailure = stopOnFailure;
    state.stopped = false;
    const tests = [];
    state.onTest = (test) => tests.push(test);
    const argv = { ...baseArgv };
    if (testFiles) {
      argv.runTestsByPath = true;
      argv._ = testFiles;
      argv.testNamePattern = `^(?:${names.map(escape).join('|')})$`;
    }

    try {
      const { results } = await jest.runCLI(argv, [root]);
      const errors = results.testResults
        .filter((file) => file.testExecError)
        .map((file) => ({ file: file.testFilePath, message: file.testExecError.message }));
      return { tests, errors, limitReached: runtime.limitReached, loopStopped: runtime.loopStopped };
    } finally {
      runtime.activate(0);
      runtime.capture = false;
      state.onTest = () => {};
    }
  }

  const testFiles = new Map();

  async function coverage() {
    const { tests, errors } = await run({ active: 0, capture: true, stopOnFailure: false });
    for (const test of tests) testFiles.set(test.id, test.file);
    const staticIds = [...state.staticHits.keys()].sort((a, b) => a - b);
    return {
      tests: tests.map((test) => ({ ...test, line: null })),
      staticHits: staticIds,
      staticHitCounts: staticIds.map((id) => state.staticHits.get(id)),
      mutants: project.mutants.length,
      errors: errors.map((e) => `${e.file}: ${e.message}`),
    };
  }

  // Tests are ids from the coverage pass, or { id, file } when this process did not run the coverage pass itself.
  async function runMutant(mutant, requested, hitLimit = 0, watch = {}) {
    const wanted = new Map();
    for (const test of requested) {
      const id = typeof test === 'string' ? test : test.id;
      const file = typeof test === 'string' ? testFiles.get(id) : test.file ?? fileOf(id);
      wanted.set(id, file);
    }

    const names = [...new Set([...wanted.keys()].map(nameOf))];
    const { tests, errors, limitReached, loopStopped } = await run({ active: mutant, capture: false, stopOnFailure: true, files: [...new Set(wanted.values())], names, hitLimit, watch });
    const failed = tests.filter((t) => t.state === 'failed');
    let killedBy = (failed.find((t) => wanted.has(t.id)) ?? failed[0])?.id ?? null;
    // A mutant in code that runs on import can stop a test file from loading: that is a kill too.
    if (killedBy === null && errors.length > 0) killedBy = `${errors[0].file}: ${errors[0].message}`;
    // Past its hit limit the mutant threw to break out of a loop: the runner reports it as a timeout, not a kill.
    return { killedBy, ran: tests.filter((t) => wanted.has(t.id)).length, hitLimit: limitReached, ...(loopStopped && { loopStopped }) };
  }

  return {
    name: 'jest',
    project,
    async handle(request) {
      switch (request.cmd) {
        case 'coverage':
          return coverage();
        case 'run':
          return runMutant(request.mutant, request.tests, request.hitLimit ?? 0, request.watch);
        case 'exit':
          return { closed: true };
        default:
          throw new Error(`Unknown command ${request.cmd}`);
      }
    },
  };
}
