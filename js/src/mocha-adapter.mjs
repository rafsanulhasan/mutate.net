// Mocha: its own command line does all of the loading (config files, --require, root hooks, ESM, --ui), up to the
// call of Mocha.prototype.run, which is caught here. The caught instance is then run once per request.
import { existsSync } from 'node:fs';
import { createRequire } from 'node:module';
import path from 'node:path';
import { pathToFileURL } from 'node:url';
import { SEPARATOR } from './recorder.mjs';

/** Mocha 12 is ESM with some .cjs files; earlier versions are CommonJS with .js files. */
async function loadPart(directory, name) {
  const file = [`${name}.cjs`, `${name}.js`].map((f) => path.join(directory, f)).find(existsSync);
  if (!file) throw new Error(`mutate.net cannot drive this version of Mocha: ${name} is missing in ${directory}. Mocha 8.2 or later is needed.`);
  const module = await import(pathToFileURL(file).href);
  return module.default && typeof module.default === 'object' ? { ...module.default, ...module } : module;
}

export async function load({ config }) {
  const require = createRequire(path.join(process.cwd(), 'package.json'));
  const mochaPackage = path.dirname(require.resolve('mocha/package.json'));
  const { loadOptions } = await loadPart(mochaPackage, 'lib/cli/options');
  const { isNodeFlag, unparseNodeFlags } = await loadPart(mochaPackage, 'lib/cli/node-flags');

  const nodeOptions = {};
  const options = {};
  for (const [name, value] of Object.entries(loadOptions(config ? ['--config', config] : []))) {
    if (isNodeFlag(name)) nodeOptions[name.replace(/^v8-(?!options)/, '')] = value;
    else options[name] = value;
  }

  const nodeArgs = [...(options['node-option'] ?? []).map((option) => `--${option}`), ...unparseNodeFlags(nodeOptions)];
  if (nodeArgs.length > 0 && !process.env.MUTATE_NODE_ARGS_APPLIED) return { nodeArgs };

  for (const name of ['node-option', 'reporter-option', 'reporterOption', 'reporterOptions', 'O', 'R', 'watch', 'w', 'parallel', 'p', 'jobs', 'j', 'bail', 'b']) delete options[name];
  Object.assign(options, { reporter: 'dot', parallel: false, watch: false, bail: false });

  const exported = await import(pathToFileURL(require.resolve('mocha')).href);
  const Mocha = exported.default ?? exported;
  const originalRun = Mocha.prototype.run;
  const { main } = await loadPart(mochaPackage, 'lib/cli/cli');
  const mocha = await new Promise((resolve, reject) => {
    const exit = process.exit;
    const failed = (error) => reject(error instanceof Error ? error : new Error(String(error)));
    // The command line prints a load error and exits.
    process.exit = (code) => {
      throw new Error(`Mocha could not load the tests (exit code ${code}).`);
    };
    const printed = [];
    const consoleError = console.error;
    console.error = (...args) => {
      printed.push(...args);
      consoleError(...args);
    };
    const onRejection = (error) => failed(printed.find((p) => p instanceof Error) ?? (printed.length ? printed.join(' ').trim() : error));
    process.on('unhandledRejection', onRejection);
    process.on('uncaughtException', onRejection);
    const settled = () => {
      process.exit = exit;
      console.error = consoleError;
      process.off('unhandledRejection', onRejection);
      process.off('uncaughtException', onRejection);
    };
    Mocha.prototype.run = function run() {
      settled();
      resolve(this);
      return { on() {}, abort() {} };
    };
    try {
      Promise.resolve(main([], options)).catch(onRejection);
    } catch (error) {
      onRejection(error);
    }
  });

  mocha.cleanReferencesAfterRun(false);
  return { run: (request) => run(mocha, originalRun, request) };
}

function allSuites(suite) {
  return [suite, ...suite.suites.flatMap(allSuites)];
}

/** The suites around a test or hook, innermost first; a suite is the group its before and after hooks serve. */
function suitesAround(runnable) {
  const suites = [];
  for (let suite = runnable.parent; suite; suite = suite.parent) suites.push(suite);
  return suites;
}

const fileOf = (test) => test.file ?? suitesAround(test).find((suite) => suite.file)?.file ?? null;
const idOf = (test) => `${path.relative(process.cwd(), fileOf(test) ?? '')}${SEPARATOR}${test.fullTitle()}`;

async function run(mocha, originalRun, { ids, bail, recorder }) {
  for (const suite of allSuites(mocha.suite)) suite.bail(bail);
  if (ids) {
    // Mocha only asks the filter for a match on the full title, so an object with test() will do.
    const names = new Set([...ids].map((id) => id.slice(id.indexOf(SEPARATOR) + 1)));
    mocha.options.grep = { test: (title) => names.has(title) };
    mocha.options.invert = false;
  } else {
    delete mocha.options.grep;
  }

  mocha._reporter = function reporter(runner) {
    runner.on('test', (test) => recorder.testStarted({ id: idOf(test), name: test.fullTitle(), file: fileOf(test), groups: suitesAround(test) }));
    runner.on('test end', (test) => {
      if (test.pending || test.isPending?.()) return;
      recorder.testFinished(test.state === 'failed' ? 'failed' : 'passed', test.duration ?? 0);
    });
    runner.on('hook end', (hook) => {
      if (hook.title.startsWith('"after each"')) recorder.afterTest();
      else if (/^"(before|after) all"/.test(hook.title)) recorder.shared(hook.parent);
    });
    runner.on('fail', (runnable, error) => {
      if (runnable.type === 'hook') {
        if (/each" hook/.test(runnable.title) && recorder.current) recorder.fail(recorder.current);
        else recorder.groupFailed(runnable.parent, `${runnable.fullTitle()}: ${error?.message ?? error}`);
      } else if (recorder.current) {
        recorder.fail(recorder.current);
      }
    });
  };

  await new Promise((resolve) => originalRun.call(mocha, resolve));
}
