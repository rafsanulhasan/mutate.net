// What runs in the browser page of a Karma run, before every other script. The function's source is served to the
// page as text (karma-adapter.mjs), so it must not use anything from outside itself.

/* c8 ignore start */
export function karmaClient(createRuntime, limitMessage, stateUrl) {
  // Karma has no way to pass data for one run to the page, so ask for it; scripts after this one need the answer.
  const request = new XMLHttpRequest();
  request.open('GET', stateUrl, false);
  request.send();
  const state = JSON.parse(request.responseText);
  const wanted = state.ids && new Set(state.ids);

  const runtime = createRuntime(limitMessage);
  runtime.activate(state.mutant, state.hitLimit);
  runtime.capture = state.capture;
  window.__mutate$ = runtime;

  const karma = window.__karma__;
  /** Hits outside any test, as [the test before, the test after, hits]: both tests' groups may have caused them. */
  const between = [];
  let staticHits = [];
  let last = null;
  const take = () => {
    const hits = [...runtime.hits];
    runtime.hits = new Map();
    return hits;
  };
  const testStarts = (name) => {
    const hits = take();
    if (hits.length > 0) between.push([last, name, hits]);
  };

  const { result, complete } = karma;
  karma.result = function (test) {
    if (!test.skipped) {
      last = [...(test.suite ?? []), test.description].join(' ');
      test.mutateHits = take();
    }

    return result.apply(karma, arguments);
  };
  karma.complete = function (summary = {}) {
    testStarts(null);
    return complete.call(karma, { ...summary, mutate: { staticHits, between, limitReached: runtime.limitReached, covered: Object.keys(window.__mutate$c ?? {}).filter((id) => id !== 'hit') } });
  };

  function hookJasmine(env) {
    const configure = env.configure;
    // The adapter sets its own filter when it starts, so join it instead of setting ours now.
    env.configure = function (options) {
      const filter = options.specFilter;
      const joined = { ...options, random: false, specFilter: (spec) => (!filter || filter(spec)) && (!wanted || wanted.has(spec.getFullName())) };
      if (state.bail) Object.assign(joined, { stopOnSpecFailure: true, stopSpecOnExpectationFailure: true });
      return configure.call(env, joined);
    };
    env.addReporter({ specStarted: (spec) => testStarts(spec.fullName) });
  }

  function hookMocha(mocha) {
    const each = mocha.suite._beforeEach;
    mocha.suite.beforeEach('mutate.net', function () {
      testStarts(this.currentTest.fullTitle());
    });
    each.unshift(each.pop());
    if (wanted) mocha.grep({ test: (name) => wanted.has(name) });
    const bail = (suite) => {
      suite.bail(state.bail);
      suite.suites.forEach(bail);
    };
    bail(mocha.suite);
  }

  // The framework's adapter sets start; Karma, or a module loader's own main script, calls it once all tests are loaded.
  let start = karma.start;
  Object.defineProperty(karma, 'start', {
    configurable: true,
    get: () => function () {
      staticHits = take();
      if (window.jasmine?.getEnv) hookJasmine(window.jasmine.getEnv());
      else if (window.mocha?.suite) hookMocha(window.mocha);
      return start.apply(karma, arguments);
    },
    set(value) {
      start = value;
    },
  });
}
/* c8 ignore stop */
