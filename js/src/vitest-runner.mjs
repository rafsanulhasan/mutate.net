// A warm Vitest instance: the mutate-js Vite plugin serves instrumented code, and the setup file switches mutants
// and records per-test coverage. Driven by server.mjs.
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { analyzeProject, findFiles, instrumentFile } from './project.mjs';
import { isHitLimitError } from './runtime.mjs';

/** A Vite plugin that serves instrumented code for the files under test. */
function mutatePlugin(project) {
  return {
    name: 'mutate-net',
    enforce: 'pre',
    transform(code, id) {
      const file = id.split('?')[0];
      const instrumented = instrumentFile(project, file);
      return instrumented === undefined ? undefined : { code: instrumented, map: null };
    },
  };
}

export async function startVitestRunner({ root, mutate = [], excludeMutators = [], setupFile, maxWorkers, project = analyzeProject(root, findFiles(root, mutate), { excludeMutators }) }) {
  // Vitest starts a process for every test file of every run. Node.js then loads Vitest itself, and jsdom, as compiled before.
  process.env.NODE_COMPILE_CACHE ??= path.join(root, '.mutate', 'node-compile-cache');
  const { createVitest } = await import(pathToFileURL(resolveVitest(root)).href);
  const results = new Map();
  let onResult = null;
  const reporter = {
    onTestCaseResult(testCase) {
      results.set(testCase.id, testCase);
      onResult?.(testCase);
    },
  };

  // Where each test file goes in the next run. Vitest's own order (failed and slow files first) would undo the caller's.
  let order = new Map();
  class CallerSequencer {
    shard(files) {
      return files;
    }

    sort(files) {
      return [...files].sort((a, b) => (order.get(a.moduleId) ?? 0) - (order.get(b.moduleId) ?? 0));
    }
  }

  const vitest = await createVitest(
    {
      root,
      sequence: { sequencer: CallerSequencer },
      watch: false,
      reporters: [reporter],
      silent: true,
      coverage: { enabled: false },
      includeTaskLocation: true,
      // Vitest 5 caches transformed modules on disk across processes and runs. Its key does not cover the mutant
      // numbering, which changes with the files and filters of a run, so a cached file could carry stale ids.
      fsModuleCache: false,
      // mutate.net runs several of these processes side by side, one mutant each: one worker apiece is enough.
      maxWorkers: maxWorkers ?? 1,
    },
    {
      plugins: [
        mutatePlugin(project),
        {
          name: 'mutate-net-setup',
          config(config) {
            config.test ??= {};
            const existing = config.test.setupFiles ?? [];
            config.test.setupFiles = [...(Array.isArray(existing) ? existing : [existing]), setupFile];
          },
          // Vite refuses files outside the project to tests with a browser-like environment (jsdom, happy-dom).
          configResolved(config) {
            config.server.fs.allow.push(path.dirname(setupFile));
          },
        },
      ],
    },
  );

  const specifications = await vitest.globTestSpecifications();

  function provide(active, capture, hitLimit = 0, watch = {}) {
    for (const p of vitest.projects) {
      p.provide('mutateActive', active);
      p.provide('mutateCapture', capture);
      p.provide('mutateHitLimit', hitLimit);
      p.provide('mutateWatch', watch);
    }
  }

  /**
   * With `on`, the test process itself stops at the first failure. Cancelling from here comes too late when the next test
   * never ends: the mutant would time out although a test had found it.
   */
  function stopAtFailure(on) {
    for (const p of vitest.projects) p.config.bail = on ? 1 : 0;
  }

  async function coverage() {
    stopAtFailure(false);
    provide(0, true);
    results.clear();
    const run = await vitest.runTestSpecifications(specifications, true);
    const staticHits = new Map();
    const errors = [];
    for (const module of run.testModules) {
      for (const error of module.errors()) errors.push(`${module.moduleId}: ${error.message}`);
      const meta = module.meta() ?? {};
      (meta.mutateStaticHits ?? []).forEach((id, i) => staticHits.set(id, (staticHits.get(id) ?? 0) + (meta.mutateStaticHitCounts?.[i] ?? 1)));
    }

    const tests = [...results.values()].map((test) => ({
      id: test.id,
      name: test.fullName,
      file: test.module.moduleId,
      line: test.location?.line ?? null,
      state: test.result().state,
      duration: test.diagnostic()?.duration ?? 0,
      hits: test.meta()?.mutateHits ?? [],
      hitCounts: test.meta()?.mutateHitCounts ?? [],
    }));
    const staticIds = [...staticHits.keys()].sort((a, b) => a - b);
    return { tests, staticHits: staticIds, staticHitCounts: staticIds.map((id) => staticHits.get(id)), mutants: project.mutants.length, errors };
  }

  // Tests are ids from the coverage pass, or { id, file } when this process did not run the coverage pass itself.
  async function runMutant(mutant, tests, hitLimit = 0, watch = {}) {
    provide(mutant, false, hitLimit, watch);
    stopAtFailure(true);
    results.clear();
    const byFile = new Map();
    for (const spec of specifications) byFile.set(spec.moduleId, spec);
    const files = new Map();
    const wanted = new Set();
    for (const test of tests) {
      const id = typeof test === 'string' ? test : test.id;
      const file = typeof test === 'string' ? testFiles.get(id) : test.file;
      wanted.add(id);
      if (file && byFile.has(file)) {
        if (!files.has(file)) files.set(file, []);
        files.get(file).push(id);
      }
    }

    order = new Map([...files.keys()].map((file, i) => [file, i]));
    const specs = [...files].map(([file, ids]) => byFile.get(file).project.createSpecification(file, { testIds: ids }));
    let killedBy = null;
    let limitReached = false;
    let loopStopped = false;
    /** Whether a limit stopped the test or the file with this meta, and which. */
    const stopIn = (meta) => {
      loopStopped ||= meta?.mutateHitLimit === 'loop';
      return meta?.mutateHitLimit !== undefined;
    };
    const hitLimitIn = (test) => stopIn(test.meta()) || (test.result().errors ?? []).some(isHitLimitError);
    onResult = (test) => {
      if (hitLimit && hitLimitIn(test)) limitReached = true;
      if (wanted.has(test.id) && test.result().state === 'failed' && killedBy === null) {
        killedBy = test.id;
        vitest.cancelCurrentRun('test-failure').catch(() => {});
      }
    };
    let run;
    try {
      run = await vitest.runTestSpecifications(specs, false);
    } finally {
      onResult = null;
    }

    if (killedBy === null) {
      for (const [id, test] of results) {
        if (wanted.has(id) && test.result().state === 'failed') {
          killedBy = id;
          break;
        }
      }
    }

    // A mutant in code that runs on import can stop a test file from loading: its tests never run, and the file
    // reports the error instead. That is a kill too.
    if (killedBy === null) {
      const broken = run?.testModules.find((module) => module.errors().length > 0);
      if (broken) killedBy = `${broken.moduleId}: ${broken.errors()[0].message}`;
    }

    // Past its hit limit the mutant threw to break out of a loop: the runner reports it as a timeout, not a kill.
    if (hitLimit && !limitReached) {
      limitReached = [...results.values()].some(hitLimitIn)
        || (run?.testModules ?? []).some((module) => stopIn(module.meta()) || module.errors().some(isHitLimitError));
    }

    return { killedBy, ran: [...results.keys()].filter((id) => wanted.has(id)).length, hitLimit: limitReached, ...(loopStopped && { loopStopped }) };
  }

  const testFiles = new Map();
  return {
    name: 'vitest',
    project,
    async handle(request) {
      switch (request.cmd) {
        case 'coverage': {
          const result = await coverage();
          for (const test of result.tests) testFiles.set(test.id, test.file);
          return result;
        }
        case 'run':
          return runMutant(request.mutant, request.tests, request.hitLimit ?? 0, request.watch);
        case 'exit':
          await vitest.close();
          return { closed: true };
        default:
          throw new Error(`Unknown command ${request.cmd}`);
      }
    },
  };
}

/** Uses the project's own Vitest, so its version and configuration apply. */
function resolveVitest(root) {
  const { createRequire } = globalThis.process.getBuiltinModule('node:module');
  const require = createRequire(path.join(root, 'package.json'));
  return require.resolve('vitest/node');
}

export const setupFilePath = fileURLToPath(new URL('./vitest-setup.mjs', import.meta.url));
