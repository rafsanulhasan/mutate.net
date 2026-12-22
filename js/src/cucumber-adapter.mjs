// Cucumber: its JavaScript API loads the support code (step definitions and hooks) once and runs scenarios with it
// for every request. A test is one scenario, or one row of a scenario outline, named by its feature file and line.
import { createRequire } from 'node:module';
import path from 'node:path';
import { Writable } from 'node:stream';
import { pathToFileURL } from 'node:url';

const ALL = 'all';
const PASSING = new Set(['PASSED', 'SKIPPED']);

export async function load({ config }) {
  const require = createRequire(path.join(process.cwd(), 'package.json'));
  const api = await import(pathToFileURL(require.resolve('@cucumber/cucumber/api')).href);
  const quiet = () => new Writable({ write: (chunk, encoding, done) => done() });
  const environment = { cwd: process.cwd(), stdout: quiet(), stderr: process.stderr, env: process.env };
  const { runConfiguration } = await api.loadConfiguration({ ...(config ? { file: config } : {}), provided: { parallel: 0, publish: false } }, environment);
  runConfiguration.formats = { ...runConfiguration.formats, stdout: 'progress', files: {}, publish: false };
  runConfiguration.sources = { ...runConfiguration.sources, order: 'defined' };
  const support = await api.loadSupport(runConfiguration, environment);
  return { run: (request) => run(api, runConfiguration, support, environment, request) };
}

/** Ast node id -> line, for every scenario and example row of a feature file. */
function collectLines(children, lines) {
  for (const { scenario, rule } of children) {
    if (rule) collectLines(rule.children, lines);
    if (!scenario) continue;
    lines.set(scenario.id, scenario.location.line);
    for (const { tableBody } of scenario.examples) for (const row of tableBody ?? []) lines.set(row.id, row.location.line);
  }
}

async function run(api, configuration, support, environment, { ids, bail, recorder }) {
  const lines = new Map();
  const pickles = new Map();
  const cases = new Map();
  let failed = false;
  let started = 0;
  const onMessage = (message) => {
    if (message.gherkinDocument?.feature) collectLines(message.gherkinDocument.feature.children, lines);
    else if (message.pickle) pickles.set(message.pickle.id, message.pickle);
    else if (message.testCase) cases.set(message.testCase.id, pickles.get(message.testCase.pickleId));
    else if (message.testCaseStarted) {
      recorder.shared(ALL);
      const pickle = cases.get(message.testCaseStarted.testCaseId);
      const line = lines.get(pickle.astNodeIds.at(-1));
      const uri = pickle.uri.split(path.sep).join('/');
      failed = false;
      started = performance.now();
      recorder.testStarted({ id: `${uri}:${line}`, name: `${pickle.name} (line ${line})`, file: path.resolve(uri), line, groups: [ALL] });
    } else if (message.testStepFinished) {
      if (!PASSING.has(message.testStepFinished.testStepResult.status)) failed = true;
    } else if (message.testCaseFinished) {
      const final = !message.testCaseFinished.willBeRetried;
      recorder.testFinished(failed && final ? 'failed' : 'passed', performance.now() - started);
    }
  };

  const options = { ...configuration, runtime: { ...configuration.runtime, failFast: bail, parallel: 0 }, support };
  if (ids) options.sources = { ...configuration.sources, paths: [...ids] };
  try {
    const { success } = await api.runCucumber(options, environment, onMessage);
    recorder.shared(ALL);
    if (!success && recorder.failures.length === 0) recorder.groupFailed(ALL, 'The Cucumber run failed outside a scenario (a BeforeAll or AfterAll hook, or a feature file that does not parse).');
  } catch (error) {
    recorder.groupFailed(ALL, String(error?.message ?? error));
  }
}
