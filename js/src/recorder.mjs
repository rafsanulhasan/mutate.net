// Collects one run's test results and which mutants each test reached, for the frameworks a test worker drives.
//
// Hits between tests come from hooks that run once for a group of tests (before, beforeAll, BeforeAll and their
// after counterparts). Any test of that group depends on them, so they count for all of the group's tests.

/** Test ids are the test file's path and the test's full name, joined by a character neither can contain. */
export const SEPARATOR = '\u001f';

export function addHits(target, hits) {
  for (const [id, count] of hits) target.set(id, (target.get(id) ?? 0) + count);
}

export class Recorder {
  constructor(runtime) {
    this.runtime = runtime;
    /** Id -> { id, name, file, line, groups, state, duration, hits } */
    this.tests = new Map();
    /** Group -> hits of its shared hooks. */
    this.groups = new Map();
    /** What failed: { id } for a test, { group, message } for a shared hook or a whole file. */
    this.failures = [];
    this.current = null;
  }

  take() {
    const hits = this.runtime.hits;
    this.runtime.hits = new Map();
    return hits;
  }

  /** Counts the hits since the last call for every test in `group`. */
  shared(group) {
    const hits = this.take();
    if (hits.size === 0) return;
    if (!this.groups.has(group)) this.groups.set(group, new Map());
    addHits(this.groups.get(group), hits);
  }

  testStarted({ id, name, file, line = null, groups = [] }) {
    // Two tests may have the same name in one file: they are one test to mutate.net.
    this.current = this.tests.get(id) ?? { id, name, file, line, groups, state: 'passed', duration: 0, hits: new Map() };
    this.tests.set(id, this.current);
  }

  testFinished(state, duration = 0) {
    const test = this.current;
    if (!test) return;
    addHits(test.hits, this.take());
    test.duration += duration;
    if (state === 'failed') this.fail(test);
  }

  /** Counts the hits since the last call for the test that ran last (hooks that run after each test). */
  afterTest() {
    if (this.current) addHits(this.current.hits, this.take());
  }

  fail(test) {
    if (test.state !== 'failed') this.failures.push({ id: test.id });
    test.state = 'failed';
  }

  groupFailed(group, message) {
    this.failures.push({ group, message });
  }

  results() {
    return [...this.tests.values()].map((test) => {
      const hits = new Map(test.hits);
      for (const group of test.groups) addHits(hits, this.groups.get(group) ?? []);
      return { id: test.id, name: test.name, file: test.file, line: test.line, state: test.state, duration: test.duration, hits: [...hits.keys()], hitCounts: [...hits.values()] };
    });
  }
}
