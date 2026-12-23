// The command runner's hit limit: counted by the instrumented code itself, whatever runner the command starts.
import { after, before, describe, test } from 'node:test';
import assert from 'node:assert/strict';
import { existsSync, mkdirSync, mkdtempSync, rmSync, symlinkSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { startCommandRunner } from '../src/process-runner.mjs';

const samples = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..', 'samples');
const SOURCE = `exports.sum = (n) => { let total = 0; for (let i = 0; i < n; i++) total += i; return total; };
exports.add = (a, b) => a + b;
`;
const SCRIPT = `const assert = require('node:assert');
const { sum, add } = require('./src/a.js');
assert.equal(sum(100), 4950);
assert.equal(add(1, 2), 3);
`;
const TESTS = `const assert = require('node:assert');
const { sum, add } = require('../src/a.js');
test('sums', () => { assert.equal(sum(100), 4950); });
test('adds', () => { assert.equal(add(1, 2), 3); });
`;
/** Goes on for a minute whatever the mutant does, like a long suite whose other tests still run. */
const SLOW = `try { require('./src/a.js').sum(100); } catch {}
if (process.env.MUTATE_ACTIVE_MUTANT !== '0') setTimeout(() => {}, 60000);
`;

const commands = [
  { name: 'a script', command: 'node script.js' },
  { name: 'Jest, which gives each test file its own global scope', command: 'jest', packages: 'jest-calculator' },
  { name: 'Mocha', command: 'mocha test/a.test.js --ui tdd', packages: 'mocha-calculator' },
  { name: 'Vitest', command: 'vitest run --globals', packages: 'js-calculator' },
];

for (const { name, command, packages } of commands) {
  const modules = packages && path.join(samples, packages, 'node_modules');
  describe(name, { skip: modules && !existsSync(modules) && `npm ci in samples/${packages} first` }, () => {
    let root;
    let runner;
    const mutant = (original, replacement) => runner.project.mutants.find((m) => m.originalText === original && m.replacementText === replacement).id;
    before(async () => {
      root = mkdtempSync(path.join(tmpdir(), 'mutate-js-'));
      mkdirSync(path.join(root, 'src'));
      mkdirSync(path.join(root, 'test'));
      if (modules) symlinkSync(modules, path.join(root, 'node_modules'), 'junction');
      writeFileSync(path.join(root, 'package.json'), '{}');
      writeFileSync(path.join(root, 'src/a.js'), SOURCE);
      writeFileSync(path.join(root, 'script.js'), SCRIPT);
      writeFileSync(path.join(root, 'slow.js'), SLOW);
      writeFileSync(path.join(root, 'test/a.test.js'), TESTS);
      runner = await startCommandRunner({ root, mutate: ['src/**'], command });
    });
    after(async () => {
      await runner?.handle({ cmd: 'exit' });
      rmSync(root, { recursive: true, force: true });
    });

    test('counts what the tests reach, never too low', async () => {
      const { tests: [all], errors } = await runner.handle({ cmd: 'coverage' });
      assert.deepEqual(errors, []);
      const count = (id) => all.hitCounts[all.hits.indexOf(id)];
      const loop = count(mutant('i++', 'i--'));
      assert.ok(loop >= 100 && loop <= 200, `counted ${loop} for 100 hits`);
      assert.equal(count(mutant('a + b', 'a - b')), 0);
    });

    test('an endless loop ends at the limit, and other mutants keep their verdicts', async () => {
      const run = (id) => runner.handle({ cmd: 'run', mutant: id, hitLimit: 1000, tests: [command] });
      assert.deepEqual(await run(mutant('i++', 'i--')), { killedBy: null, ran: 1, hitLimit: true, busy: false });
      assert.deepEqual(await run(mutant('a + b', 'a - b')), { killedBy: command, ran: 1, hitLimit: false, busy: false });
    });
  });
}

test('a command that goes on after the limit is reported as busy', async () => {
  const root = mkdtempSync(path.join(tmpdir(), 'mutate-js-'));
  mkdirSync(path.join(root, 'src'));
  writeFileSync(path.join(root, 'package.json'), '{}');
  writeFileSync(path.join(root, 'src/a.js'), SOURCE);
  writeFileSync(path.join(root, 'slow.js'), SLOW);
  const runner = await startCommandRunner({ root, mutate: ['src/**'], command: process.platform === 'win32' ? 'node slow.js' : 'exec node slow.js' });
  const started = performance.now();
  const { id } = runner.project.mutants.find((m) => m.replacementText === 'i--');

  const answer = await runner.handle({ cmd: 'run', mutant: id, hitLimit: 1000, tests: [] });

  assert.deepEqual(answer, { killedBy: null, ran: 1, hitLimit: true, busy: true });
  assert.ok(performance.now() - started < 20000);
  await runner.handle({ cmd: 'exit' });
});
