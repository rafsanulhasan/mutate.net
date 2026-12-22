import { test } from 'node:test';
import assert from 'node:assert/strict';
import { existsSync, lstatSync, mkdirSync, mkdtempSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { analyzeProject } from '../src/project.mjs';
import { anchorOutsidePaths, createSandbox } from '../src/sandbox.mjs';

function project(files) {
  const root = path.join(mkdtempSync(path.join(tmpdir(), 'mutate-js-')), 'app');
  for (const [name, text] of Object.entries(files)) {
    mkdirSync(path.dirname(path.join(root, name)), { recursive: true });
    writeFileSync(path.join(root, name), text);
  }

  return root;
}

const FILES = {
  'src/a.ts': 'export const add = (a: number, b: number) => a + b;\n',
  'test/a.test.ts': 'import "../src/a";\n',
  'data.json': '{}',
  'node_modules/dep/index.js': 'module.exports = 1;\n',
  '.git/config': '',
};

test('the copy has instrumented sources, linked packages and no version control', () => {
  const root = project(FILES);
  const sandbox = createSandbox(root, analyzeProject(root, ['src/a.ts']));
  const read = (name) => readFileSync(path.join(sandbox.directory, name), 'utf8');

  assert.match(read('src/a.ts'), /^\/\/ @ts-nocheck\n[^]*__mutate\$\.is\(1\)/);
  assert.equal(read('test/a.test.ts'), `// @ts-nocheck\n${FILES['test/a.test.ts']}`);
  assert.ok(lstatSync(path.join(sandbox.directory, 'node_modules')).isSymbolicLink());
  assert.equal(read('node_modules/dep/index.js'), FILES['node_modules/dep/index.js']);
  assert.ok(!existsSync(path.join(sandbox.directory, '.git')));
  assert.equal(sandbox.original(path.join(sandbox.directory, 'test', 'a.test.ts')), path.join(root, 'test', 'a.test.ts'));

  sandbox.remove();
  assert.ok(!existsSync(path.join(root, '.mutate')));
  assert.ok(existsSync(path.join(root, 'node_modules', 'dep', 'index.js')));
});

test('the fingerprint follows the files that are not mutated', () => {
  const fingerprint = (files) => {
    const root = project(files);
    const sandbox = createSandbox(root, analyzeProject(root, ['src/a.ts']));
    try {
      return sandbox.fingerprint();
    } finally {
      sandbox.remove();
    }
  };
  const original = fingerprint(FILES);
  assert.equal(fingerprint({ ...FILES, 'src/a.ts': 'export const add = (a: number, b: number) => b + a;\n' }), original);
  assert.notEqual(fingerprint({ ...FILES, 'test/a.test.ts': '// changed\n' }), original);
});

test('a tsconfig that points out of the project keeps pointing there', () => {
  const root = path.resolve('/repo/packages/app');
  const base = path.resolve('/repo/tsconfig.base.json').split(path.sep).join('/');
  assert.equal(anchorOutsidePaths('{ "extends": "../../tsconfig.base.json" }', root, root), `{ "extends": "${base}" }`);
  assert.equal(anchorOutsidePaths('{ "extends": "../tsconfig.json" }', root, path.join(root, 'test')), '{ "extends": "../tsconfig.json" }');
});
