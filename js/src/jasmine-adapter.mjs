// Jasmine: loads the project's configuration, helpers and specs once and executes the same environment again for
// every request (autoCleanClosures keeps the spec functions for the next run).
import { createRequire } from 'node:module';
import path from 'node:path';
import { pathToFileURL } from 'node:url';
import { SEPARATOR } from './recorder.mjs';

const ROOT_GROUP = '';

export async function load({ config }) {
  const require = createRequire(path.join(process.cwd(), 'package.json'));
  const exported = await import(pathToFileURL(require.resolve('jasmine')).href);
  const Jasmine = exported.default ?? exported;
  const jasmine = new Jasmine({ projectBaseDir: process.cwd() });
  jasmine.exitOnCompletion = false;
  await jasmine.loadConfigFile(config ?? process.env.JASMINE_CONFIG_PATH);
  if (typeof jasmine.loadSpecs !== 'function' || typeof jasmine.loadHelpers !== 'function') {
    throw new Error('mutate.net cannot drive this version of Jasmine: Jasmine 4 or later is needed.');
  }

  await jasmine.globalSetup_?.();

  // The version of Jasmine decides whether a result names its file; knowing which file is loading always works.
  const files = new Map();
  let loading = null;
  const { it, fit, xit } = globalThis;
  for (const [name, original] of Object.entries({ it, fit, xit })) {
    if (typeof original !== 'function') continue;
    globalThis[name] = (...args) => {
      const spec = original(...args);
      if (spec?.id !== undefined) files.set(spec.id, loading);
      return spec;
    };
  }

  // A suite takes this setting when it is created.
  jasmine.env.configure({ autoCleanClosures: false, random: false });
  await jasmine.loadRequires();
  await jasmine.loadHelpers();
  const loader = jasmine.loader;
  const loadFile = loader.load;
  loader.load = function load(file, ...rest) {
    loading = path.resolve(file);
    return loadFile.call(this, file, ...rest);
  };
  await jasmine.loadSpecs();
  Object.assign(globalThis, { it, fit, xit });
  jasmine.clearReporters();
  return { run: (request) => run(jasmine, files, request) };
}

async function run(jasmine, files, { ids, bail, recorder }) {
  const { env } = jasmine;
  const idOf = (id, fullName) => `${path.relative(process.cwd(), files.get(id) ?? '')}${SEPARATOR}${fullName}`;
  env.configure({
    stopOnSpecFailure: bail,
    ...(bail ? { stopSpecOnExpectationFailure: true } : {}),
    specFilter: (spec) => ids === null || ids.has(idOf(spec.id, spec.getFullName())),
  });
  env.clearReporters();

  // The suites open now, outermost first. Jasmine does not report hooks, so hits between specs count for every
  // spec of the outermost open suite, which any beforeAll or afterAll there belongs to.
  const open = [];
  const group = () => open[0] ?? ROOT_GROUP;
  const failures = (result, scope) => {
    for (const failure of result?.failedExpectations ?? []) recorder.groupFailed(scope, failure.message);
  };
  env.addReporter({
    suiteStarted(suite) {
      recorder.shared(group());
      open.push(suite.id);
    },
    suiteDone(suite) {
      if (open.at(-1) !== suite.id) return;
      recorder.shared(group());
      failures(suite, open[0]);
      open.pop();
    },
    specStarted(spec) {
      recorder.shared(group());
      recorder.testStarted({ id: idOf(spec.id, spec.fullName), name: spec.fullName, file: files.get(spec.id) ?? null, groups: [ROOT_GROUP, ...open.slice(0, 1)] });
    },
    specDone(spec) {
      if (['excluded', 'pending', 'disabled'].includes(spec.status)) {
        recorder.tests.delete(idOf(spec.id, spec.fullName));
        return;
      }

      recorder.testFinished(spec.status === 'failed' ? 'failed' : 'passed', spec.duration ?? 0);
    },
    jasmineDone(result) {
      recorder.shared(ROOT_GROUP);
      failures(result, ROOT_GROUP);
    },
  });
  await env.execute();
}
