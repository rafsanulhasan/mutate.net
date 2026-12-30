// Drives a real Vitest over a small project: which test kills, and that nothing runs after it.
import assert from 'node:assert/strict';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { after, before, test } from 'node:test';
import { setupFilePath, startVitestRunner } from '../src/vitest-runner.mjs';

let root;
let runner;
let coverage;
const compileCache = process.env.NODE_COMPILE_CACHE;

before(async () => {
  // Inside js/, so the project finds its Vitest.
  const parent = path.join(import.meta.dirname, 'fixtures');
  mkdirSync(parent, { recursive: true });
  root = mkdtempSync(path.join(parent, 'vitest-'));
  mkdirSync(path.join(root, 'src'));
  mkdirSync(path.join(root, 'test'));
  const file = (name, text) => writeFileSync(path.join(root, name), text);
  file('package.json', '{ "name": "small", "private": true, "type": "module" }');
  file('src/add.js', 'export function add(a, b) {\n  return a + b;\n}\n');
  const imports = "import { expect, test } from 'vitest';\nimport { add } from '../src/add.js';\n";
  file('test/first.test.js', `${imports}test('first', () => expect(add(1, 2)).toBe(3));\n`);
  // With "a - b" the first test here fails and the next one never ends.
  file('test/second.test.js', `${imports}test('fails', () => expect(add(1, 2)).toBe(3));\ntest('never ends', () => { while (add(1, 2) !== 3); });\n`);
  file('test/weak.test.js', `${imports}test('weak', () => expect(add(1, 0)).toBe(1));\n`);
  runner = await startVitestRunner({ root, setupFile: setupFilePath });
  coverage = await runner.handle({ cmd: 'coverage' });
});

after(async () => {
  await runner?.handle({ cmd: 'exit' });
  rmSync(root, { recursive: true, force: true });
  if (compileCache === undefined) delete process.env.NODE_COMPILE_CACHE;
  // Vitest sets it when a test fails, and here some should.
  process.exitCode = 0;
});

const minus = () => runner.project.mutants.find((m) => m.originalText === 'a + b' && m.replacementText === 'a - b').id;
const named = (...names) => names.map((name) => coverage.tests.find((t) => t.name === name)).map(({ id, file }) => ({ id, file }));
const run = (...names) => runner.handle({ cmd: 'run', mutant: minus(), tests: named(...names), hitLimit: 0 });

test('the coverage pass runs every test', () => {
  assert.deepEqual(coverage.tests.map((t) => `${t.name} ${t.state}`).sort(), ['fails passed', 'first passed', 'never ends passed', 'weak passed']);
});

test('test files run in the order they are asked for', async () => {
  assert.equal((await run('first', 'fails')).killedBy, named('first')[0].id);
  assert.equal((await run('fails', 'first')).killedBy, named('fails')[0].id);
});

test('nothing runs after a failure, not even a test of the same file that would never end', { timeout: 30_000 }, async () => {
  assert.equal((await run('fails', 'never ends', 'first')).killedBy, named('fails')[0].id);
});

test('a loop without the mutant in it stops at its loop limit, and the process stays usable', { timeout: 30_000 }, async () => {
  // "a - b" never gives 3: the first test is left out, so the endless loop runs. Every place but the active one counts.
  const mutant = runner.project.mutants.find((m) => m.originalText === 'a + b' && m.replacementText === 'a - b').id;
  const loopLimits = runner.project.mutants.map(() => 10_000).concat(10_000);
  const request = { cmd: 'run', mutant, tests: named('never ends'), hitLimit: 2 ** 31 - 1 };
  const stopped = await runner.handle({ ...request, watch: { after: 100, loopLimits } });
  assert.deepEqual([stopped.hitLimit, stopped.loopStopped], [true, true]);
  // The mutant's own limit is not that.
  const limited = await runner.handle({ ...request, hitLimit: 1_000 });
  assert.deepEqual([limited.hitLimit, limited.loopStopped], [true, undefined]);
  assert.equal((await run('first')).hitLimit, false);
});

test('a run after a kill starts from nothing', async () => {
  await run('first');
  assert.deepEqual(await run('weak'), { killedBy: null, ran: 1, hitLimit: false });
});

test('Node.js keeps what it compiled in the project\'s .mutate folder, unless the user chose another', () => {
  assert.equal(process.env.NODE_COMPILE_CACHE, compileCache ?? path.join(root, '.mutate', 'node-compile-cache'));
});
