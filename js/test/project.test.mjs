import { test } from 'node:test';
import assert from 'node:assert/strict';
import { mkdtempSync, writeFileSync, mkdirSync, existsSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { analyzeProject, instrumentFile } from '../src/project.mjs';

const repo = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..');
const core = path.join(repo, 'rust', 'mutate-js-core', 'target', 'release', process.platform === 'win32' ? 'mutate-js-core.exe' : 'mutate-js-core');

function project() {
  const root = mkdtempSync(path.join(tmpdir(), 'mutate-js-'));
  mkdirSync(path.join(root, 'src'));
  writeFileSync(path.join(root, 'src', 'a.js'), 'export function f(a, b) {\n  return a + b > 0 ? a : b;\n}\n');
  return root;
}

/** Runs `body` with MUTATE_JS_CORE set to `value` (undefined unsets it), then restores it. */
function withCore(value, body) {
  const saved = process.env.MUTATE_JS_CORE;
  if (value === undefined) delete process.env.MUTATE_JS_CORE;
  else process.env.MUTATE_JS_CORE = value;
  try {
    return body();
  } finally {
    if (saved === undefined) delete process.env.MUTATE_JS_CORE;
    else process.env.MUTATE_JS_CORE = saved;
  }
}

const summary = (p) => p.mutants.map((m) => `${m.mutatorId}@${m.location.startLine}:${m.location.startColumn}`);

test('"babel" and an unset MUTATE_JS_CORE both use the Babel engine', () => {
  const root = project();
  const babel = withCore('babel', () => analyzeProject(root, ['src/a.js']));
  const unset = withCore(undefined, () => analyzeProject(root, ['src/a.js']));
  assert.ok(babel.mutants.length > 0);
  assert.deepEqual(summary(babel), summary(unset));
});

test('the Rust engine finds the same mutants and writes the instrumented code', { skip: !existsSync(core) && 'cargo build --release in rust/mutate-js-core first' }, () => {
  const root = project();
  const rust = withCore(core, () => analyzeProject(root, ['src/a.js']));
  const babel = withCore('babel', () => analyzeProject(root, ['src/a.js']));
  assert.deepEqual(summary(rust), summary(babel));
  assert.match(instrumentFile(rust, path.join(root, 'src', 'a.js')), /__mutate\$\.is\(1\)/);
});

test('a Rust engine that cannot run falls back to Babel', () => {
  const root = project();
  const missing = path.join(root, 'no-such-engine.exe');
  const fallback = withCore(missing, () => analyzeProject(root, ['src/a.js']));
  const babel = withCore('babel', () => analyzeProject(root, ['src/a.js']));
  assert.deepEqual(summary(fallback), summary(babel));
});
