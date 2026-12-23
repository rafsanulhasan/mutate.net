import { test } from 'node:test';
import assert from 'node:assert/strict';
import { mkdirSync, mkdtempSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { detectRunner } from '../src/detect-runner.mjs';

function project(pkg, installed = []) {
  const root = mkdtempSync(path.join(tmpdir(), 'mutate-js-'));
  writeFileSync(path.join(root, 'package.json'), JSON.stringify(pkg));
  for (const name of installed) mkdirSync(path.join(root, 'node_modules', name), { recursive: true });
  return root;
}

const uses = (...names) => ({ devDependencies: Object.fromEntries(names.map((name) => [name, '*'])) });

for (const [expected, ...packages] of [
  ['vitest', 'jest', 'vitest'],
  ['jest', 'jest'],
  ['karma', 'karma', 'mocha', 'karma-mocha'],
  ['karma', 'karma', 'jasmine-core'],
  ['mocha', '@cucumber/cucumber', 'mocha'],
  ['jasmine', 'jasmine'],
  ['cucumber', '@cucumber/cucumber'],
  ['tap', 'tap'],
  ['tap', 'tape'],
]) {
  test(`${packages.join(' + ')} is tested with ${expected}`, () => assert.equal(detectRunner(project(uses(...packages))), expected));
}

test('without a known package the test script decides', () => {
  assert.equal(detectRunner(project({ scripts: { test: 'node --import tsx --test test/*.ts' } })), 'tap');
  assert.equal(detectRunner(project({ scripts: { test: 'ava' } })), 'command');
  assert.equal(detectRunner(project({ scripts: { test: 'run-all' } }, ['mocha'])), 'mocha');
  assert.throws(() => detectRunner(project({ scripts: { test: 'echo "Error: no test specified" && exit 1' } })), /No test runner found/);
});
