// Karma: one server and one browser stay up, and every request runs the page again. The page loads all code afresh,
// so code that runs on import sees the mutant. A script put before all others (karma-client.mjs) switches the
// mutant, picks the tests and records coverage. Works with a karma.conf file, and with the Karma builder of an
// Angular CLI project, which is started through "ng test".
import { existsSync, readFileSync, writeFileSync } from 'node:fs';
import http from 'node:http';
import { createRequire } from 'node:module';
import path from 'node:path';
import { pathToFileURL } from 'node:url';
import { createRuntime, HIT_LIMIT_MESSAGE } from './runtime.mjs';
import { karmaClient } from './karma-client.mjs';

const PLUGIN = 'mutate-net';
const STATE_PATH = '__mutate_net_state__';
const CLIENT_FILE = 'mutate-net-karma-client.js';
const CONFIG_FILES = ['karma.conf.js', 'karma.conf.cjs', 'karma.conf.mjs', 'karma.conf.ts', '.config/karma.conf.js', '.config/karma.conf.cjs'];
const AROUND = 'page';

/** The server's connection to this module: the current run, and where Karma's events go. */
const session = { state: {}, onEvent: () => {}, address: null, stop: async () => {} };

/** Adds our plugin and the settings a warm server needs to a loaded Karma configuration. */
function takeOver(config) {
  const clientFile = path.join(process.cwd(), CLIENT_FILE);
  writeFileSync(clientFile, `(${karmaClient})(${createRuntime}, ${JSON.stringify(HIT_LIMIT_MESSAGE)}, ${JSON.stringify(`${config.urlRoot ?? '/'}${STATE_PATH}`)});\n`);

  function framework(files, emitter) {
    files.unshift({ pattern: clientFile, included: true, served: true, watched: false, nocache: true });
    // What Karma's own server does to close its browsers.
    session.stop = () => emitter.emitAsync('exit');
    emitter.on('browsers_ready', () => {
      session.address = { host: config.hostname, port: config.port, path: `${config.urlRoot ?? '/'}run` };
      session.onEvent('ready');
    });
    emitter.on('spec_complete', (browser, result) => session.onEvent('spec', result));
    emitter.on('browser_complete', (browser, result) => session.onEvent('complete', result));
    emitter.on('browser_error', (browser, error) => session.onEvent('error', error));
    emitter.on('run_complete', () => session.onEvent('end'));
  }
  framework.$inject = ['config.files', 'emitter'];

  const middleware = (request, response, next) => {
    if (!request.url.split('?')[0].endsWith(STATE_PATH)) return next();
    response.writeHead(200, { 'Content-Type': 'application/json', 'Cache-Control': 'no-store' });
    response.end(JSON.stringify(session.state));
  };

  config.set({
    autoWatch: false,
    singleRun: false,
    detached: false,
    restartOnFileChange: false,
    browserNoActivityTimeout: 1_000_000,
    // One browser is enough to tell whether a mutant is caught.
    browsers: (config.browsers?.length ? config.browsers : ['ChromeHeadless']).slice(0, 1),
    // Reporters print or write files, and coverage preprocessors only slow the run down.
    reporters: [],
    preprocessors: Object.fromEntries(Object.entries(config.preprocessors ?? {}).map(([pattern, names]) => [pattern, [names].flat().filter((name) => name !== 'coverage')])),
    // Last in the list, so its script comes first on the page.
    frameworks: [...(config.frameworks ?? []), PLUGIN],
    plugins: [...(config.plugins ?? ['karma-*']), { [`framework:${PLUGIN}`]: ['factory', framework], [`middleware:${PLUGIN}`]: ['value', middleware] }],
    beforeMiddleware: [PLUGIN, ...(config.beforeMiddleware ?? [])],
    client: { ...config.client, clearContext: false },
  });
}

/** The Angular project whose "test" target runs on Karma, or null. */
function angularProject() {
  let workspace;
  try {
    workspace = JSON.parse(readFileSync('angular.json', 'utf8').replace(/^\uFEFF/, ''));
  } catch {
    return null;
  }

  for (const [name, project] of Object.entries(workspace.projects ?? {})) {
    const test = (project.architect ?? project.targets)?.test;
    if (!test) continue;
    if (/:karma$/.test(test.builder) || (/:unit-test$/.test(test.builder) && test.options?.runner === 'karma')) return { name, builder: test.builder, options: test.options ?? {}, webpack: usesWebpack(test, project.architect ?? project.targets) };
  }

  return null;
}

/** True where the builder bundles with webpack, which needs Angular's own Karma plugin; the esbuild one does not. */
function usesWebpack(test, targets) {
  if (!test.builder.startsWith('@angular-devkit/build-angular:')) return false;
  const mode = test.options?.builderMode ?? 'browser';
  return mode === 'browser' || (mode === 'detect' && !/:application$/.test(targets.build?.builder ?? ''));
}

async function startAngular(project, config, onExit) {
  const require = createRequire(path.join(process.cwd(), 'package.json'));
  const own = config ?? project.options.karmaConfig ?? CONFIG_FILES.find((file) => existsSync(file));
  globalThis[Symbol.for('mutate-net-karma')] = async (karmaConfig) => {
    if (own) {
      const file = path.resolve(own);
      const exported = await import(pathToFileURL(file).href);
      await (exported.default ?? exported)(karmaConfig);
      karmaConfig.basePath = path.resolve(path.dirname(file), karmaConfig.basePath || '.');
    } else {
      // What the builder uses for a project without a karma.conf file.
      karmaConfig.set({
        basePath: process.cwd(),
        frameworks: ['jasmine', ...(project.webpack ? ['@angular-devkit/build-angular'] : [])],
        plugins: ['karma-jasmine', 'karma-chrome-launcher', ...(project.webpack ? ['@angular-devkit/build-angular/plugins/karma'] : [])].map((name) => require(name)),
        browsers: ['ChromeHeadless'],
      });
    }

    takeOver(karmaConfig);
  };
  const wrapper = path.resolve('mutate-net-karma.conf.cjs');
  writeFileSync(wrapper, "module.exports = (config) => globalThis[Symbol.for('mutate-net-karma')](config);\n");
  const exported = await import(pathToFileURL(require.resolve('@angular/cli')).href);
  let cli = exported.default ?? exported;
  if (typeof cli !== 'function') cli = cli.default;
  process.env.NG_CLI_ANALYTICS = 'false';
  const option = /unit-test/.test(project.builder ?? '') ? '--runner-config' : '--karma-config';
  Promise.resolve(cli({ cliArgs: ['test', project.name, '--watch=true', '--progress=false', `${option}=${wrapper}`] })).then(onExit, onExit);
}

async function startKarma(config, onExit) {
  const file = config ?? CONFIG_FILES.find((name) => existsSync(name));
  if (!file) throw new Error(`No Karma configuration found (${CONFIG_FILES.join(', ')}). Name it with --test-runner-config.`);
  const require = createRequire(path.join(process.cwd(), 'package.json'));
  const exported = await import(pathToFileURL(require.resolve('karma')).href);
  const karma = exported.default ?? exported;
  const parsed = await karma.config.parseConfig(path.resolve(file), {}, { promiseConfig: true, throwErrors: true });
  takeOver(parsed);
  await new karma.Server(parsed, onExit).start();
}

export async function load({ config }) {
  await new Promise((resolve, reject) => {
    session.onEvent = (event) => {
      if (event === 'ready') resolve();
    };
    const onExit = (reason) => reject(new Error(`Karma stopped before its browser was ready (${reason?.message ?? reason}).`));
    const angular = angularProject();
    (angular ? startAngular(angular, config, onExit) : startKarma(config, onExit)).catch(reject);
  });
  return { run, stop: () => session.stop() };
}

/** Asks the server for a run, as "karma run" does. "refresh": false keeps it from reading every file again. */
function trigger() {
  return new Promise((resolve, reject) => {
    const request = http.request({ ...session.address, method: 'POST', headers: { 'Content-Type': 'application/json' } }, (response) => {
      response.resume().on('end', resolve);
    });
    request.on('error', reject);
    request.end(JSON.stringify({ refresh: false }));
  });
}

async function run({ ids, bail, capture, mutant, hitLimit, recorder }) {
  session.state = { mutant, hitLimit, capture, bail, ids: ids && [...ids] };
  let page = {};
  const groupsOf = new Map();
  await new Promise((resolve, reject) => {
    session.onEvent = (event, value) => {
      if (event === 'spec' && !value.skipped) {
        const name = [...(value.suite ?? []), value.description].join(' ');
        // Tests of one outermost suite share its beforeAll and afterAll hooks.
        groupsOf.set(name, value.suite?.[0] ?? name);
        recorder.testStarted({ id: name, name, file: null, groups: [AROUND, value.suite?.[0] ?? name] });
        recorder.runtime.hits = new Map(value.mutateHits);
        recorder.testFinished(value.success ? 'passed' : 'failed', value.time ?? 0);
      } else if (event === 'complete') {
        page = value?.mutate ?? {};
      } else if (event === 'error') {
        recorder.groupFailed(AROUND, typeof value === 'string' ? value : value?.message ?? JSON.stringify(value));
      } else if (event === 'end') {
        resolve();
      }
    };
    trigger().catch(reject);
  });

  for (const [before, after, hits] of page.between ?? []) {
    for (const group of new Set([before, after].filter((name) => name !== null).map((name) => groupsOf.get(name) ?? AROUND))) {
      recorder.runtime.hits = new Map(hits);
      recorder.shared(group);
    }
  }

  // A page cannot write the counters of a coverage run (coverage.mjs) to a file itself.
  if (process.env.MUTATE_COVERED && page.covered) writeFileSync(path.join(process.env.MUTATE_COVERED, 'page'), page.covered.join(' '));
  return { staticHits: new Map(page.staticHits), limitReached: page.limitReached };
}
