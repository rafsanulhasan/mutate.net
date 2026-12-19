// A warm Vitest instance driven over stdin/stdout, one JSON request per line. Responses are lines that start with
// "@@mutate " so anything else Vitest or the tests print to stdout is ignored by the caller.
//
//   {"id":1,"cmd":"coverage"}                      -> {"id":1,"tests":[...],"staticHits":[...]}
//   {"id":2,"cmd":"run","mutant":7,"tests":["..."]} -> {"id":2,"killedBy":"<test id>"|null,"ran":3}
//   {"id":3,"cmd":"exit"}
import path from 'node:path';
import { createInterface } from 'node:readline';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { analyzeProject, findFiles, instrumentFile } from './project.mjs';

const MARK = '@@mutate ';

function send(message) {
  process.stdout.write(MARK + JSON.stringify(message) + '\n');
}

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

export async function startRunner({ root, mutate = [], excludeMutators = [], setupFile, maxWorkers }) {
  const { createVitest } = await import(pathToFileURL(resolveVitest(root)).href);
  const files = findFiles(root, mutate);
  const project = analyzeProject(root, files, { excludeMutators });
  const results = new Map();
  let onResult = null;
  const reporter = {
    onTestCaseResult(testCase) {
      results.set(testCase.id, testCase);
      onResult?.(testCase);
    },
  };

  const vitest = await createVitest(
    {
      root,
      watch: false,
      reporters: [reporter],
      silent: true,
      coverage: { enabled: false },
      includeTaskLocation: true,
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
        },
      ],
    },
  );

  const specifications = await vitest.globTestSpecifications();

  function provide(active, capture) {
    for (const p of vitest.projects) {
      p.provide('mutateActive', active);
      p.provide('mutateCapture', capture);
    }
  }

  async function coverage() {
    provide(0, true);
    results.clear();
    const run = await vitest.runTestSpecifications(specifications, true);
    const staticHits = new Set();
    const errors = [];
    for (const module of run.testModules) {
      for (const error of module.errors()) errors.push(`${module.moduleId}: ${error.message}`);
      for (const id of module.meta()?.mutateStaticHits ?? []) staticHits.add(id);
    }

    const tests = [...results.values()].map((test) => ({
      id: test.id,
      name: test.fullName,
      file: test.module.moduleId,
      line: test.location?.line ?? null,
      state: test.result().state,
      duration: test.diagnostic()?.duration ?? 0,
      hits: test.meta()?.mutateHits ?? [],
    }));
    return { tests, staticHits: [...staticHits].sort((a, b) => a - b), mutants: project.mutants.length, errors };
  }

  // Tests are ids from the coverage pass, or { id, file } when this process did not run the coverage pass itself.
  async function runMutant(mutant, tests) {
    provide(mutant, false);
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

    const specs = [...files].map(([file, ids]) => byFile.get(file).project.createSpecification(file, { testIds: ids }));
    let killedBy = null;
    onResult = (test) => {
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

    return { killedBy, ran: [...results.keys()].filter((id) => wanted.has(id)).length };
  }

  const testFiles = new Map();
  return {
    project,
    async handle(request) {
      switch (request.cmd) {
        case 'coverage': {
          const result = await coverage();
          for (const test of result.tests) testFiles.set(test.id, test.file);
          return result;
        }
        case 'run':
          return runMutant(request.mutant, request.tests);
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

export async function serve(options) {
  let runner;
  try {
    runner = await startRunner(options);
    send({ id: 0, ready: true, mutants: runner.project.mutants.length, errors: runner.project.errors });
  } catch (error) {
    send({ id: 0, error: String(error?.stack ?? error) });
    process.exit(1);
  }

  const lines = createInterface({ input: process.stdin });
  for await (const line of lines) {
    if (!line.trim()) continue;
    let request;
    try {
      request = JSON.parse(line);
      const result = await runner.handle(request);
      send({ id: request.id, ...result });
      if (request.cmd === 'exit') break;
    } catch (error) {
      send({ id: request?.id ?? -1, error: String(error?.stack ?? error) });
    }
  }

  process.exit(0);
}

export const setupFilePath = fileURLToPath(new URL('./vitest-setup.mjs', import.meta.url));
