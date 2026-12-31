// Shared hooks, root hooks and a process that ends, with the Mocha and Jasmine of the fixtures.
import { after, before, describe, test } from 'node:test';
import assert from 'node:assert/strict';
import { existsSync, mkdirSync, mkdtempSync, rmSync, symlinkSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { startWorkerRunner } from '../src/worker-runner.mjs';

const here = path.dirname(fileURLToPath(import.meta.url));
const SOURCE = `exports.setup = () => 1 + 1;
exports.each = () => 5 * 1;
exports.shared = () => 10 - 1;
exports.add = (a, b) => a + b;
exports.quit = (x) => { if (x > 3) process.exit(3); return x; };
`;
const TESTS = `const assert = require('node:assert');
const a = require('../src/a.js');
// What a test left running keeps the output of the process open after it has ended.
process.on('exit', () => require('node:child_process').spawn(process.execPath, ['-e', 'setTimeout(() => {}, 8000)'], { stdio: 'inherit', cwd: require('node:os').tmpdir() }));
const once = typeof before === 'function' ? before : beforeAll;
let base, each;
beforeEach(() => { each = a.each(); });
describe('outer', () => {
  once(() => { base = a.setup(); });
  describe('inner', () => {
    it('uses setup', () => { assert.equal(base, 2); });
    it('uses each', () => { assert.equal(each, 5); });
  });
});
describe('other', () => {
  it('adds', () => { assert.equal(a.add(1, 2), 3); });
  it('quits', () => { assert.equal(a.quit(1), 1); });
});
describe('checked hook', () => {
  once(() => { assert.equal(a.shared(), 9); });
  it('is fine', () => {});
});
`;

for (const framework of ['mocha', 'jasmine']) {
  const packages = path.resolve(here, '..', '..', 'tests', 'fixtures', `${framework}-calculator`, 'node_modules');
  describe(framework, { skip: !existsSync(path.join(packages, framework)) && `npm ci in tests/fixtures/${framework}-calculator first` }, () => {
    let root;
    let runner;
    let coverage;
    before(async () => {
      root = mkdtempSync(path.join(tmpdir(), 'mutate-js-'));
      for (const folder of ['src', 'test', 'spec/support']) mkdirSync(path.join(root, folder), { recursive: true });
      symlinkSync(packages, path.join(root, 'node_modules'), 'junction');
      writeFileSync(path.join(root, 'package.json'), '{}');
      writeFileSync(path.join(root, 'spec/support/jasmine.json'), '{ "spec_dir": "test", "spec_files": ["*.test.js"] }');
      writeFileSync(path.join(root, 'src/a.js'), SOURCE);
      writeFileSync(path.join(root, 'test/a.test.js'), TESTS);
      runner = await startWorkerRunner({ runner: framework, root, workerFile: path.join(here, '..', 'src', 'test-worker.mjs') });
      coverage = await runner.handle({ cmd: 'coverage' });
    });
    after(async () => {
      await runner?.handle({ cmd: 'exit' });
      rmSync(root, { recursive: true, force: true, maxRetries: 10 });
    });

    const mutant = (original, replacement) => runner.project.mutants.find((m) => m.originalText === original && m.replacementText === replacement).id;
    const reachedBy = (id) => coverage.tests.filter((t) => t.hits.includes(id)).map((t) => t.name);
    const run = (id, options) => runner.handle({ cmd: 'run', mutant: id, tests: coverage.tests.filter((t) => t.hits.includes(id)), ...options });
    const nameOf = (id) => coverage.tests.find((t) => t.id === id)?.name;

    test('a shared hook counts for the tests it serves, a root hook for all', () => {
      assert.deepEqual(reachedBy(mutant('1 + 1', '1 - 1')), ['outer inner uses setup', 'outer inner uses each']);
      assert.deepEqual(reachedBy(mutant('10 - 1', '10 + 1')), ['checked hook is fine']);
      assert.equal(reachedBy(mutant('5 * 1', '5 / 1')).length, 5);
      assert.deepEqual(reachedBy(mutant('a + b', 'a - b')), ['other adds']);
    });

    test('hooks run again for every mutant, and a failing one kills through a test it serves', async () => {
      assert.equal(nameOf((await run(mutant('1 + 1', '1 - 1'))).killedBy), 'outer inner uses setup');
      assert.equal(nameOf((await run(mutant('10 - 1', '10 + 1'))).killedBy), 'checked hook is fine');
      assert.equal((await run(mutant('5 * 1', '5 / 1'))).killedBy, null);
      assert.equal(nameOf((await run(mutant('a + b', 'a - b'))).killedBy), 'other adds');
    });

    test('a mutant that ends the process is killed, and the next one gets a new process', async () => {
      const exits = runner.project.mutants.find((m) => m.originalText === 'x > 3' && m.replacementText === 'x <= 3').id;
      const start = performance.now();
      assert.match((await run(exits)).killedBy, /exit code 3/);
      assert.ok(performance.now() - start < 7000);
      assert.equal((await run(mutant('5 * 1', '5 / 1'))).killedBy, null);
    });
  });
}
