import { test } from 'node:test';
import assert from 'node:assert/strict';
import { mkdtempSync, writeFileSync, mkdirSync, symlinkSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { execFileSync } from 'node:child_process';
import ts from 'typescript';
import { analyzeProject } from '../src/project.mjs';
import { applyMutants, batches, createTypeScriptChecker, loadTypeScript, mutatedText, suspects } from '../src/ts-checker.mjs';

const cli = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', 'src', 'cli.mjs');

const SOURCE = `export function add(a: number, b: number): number {
  return a + b;
}

export const isEven = (value: number): boolean => value % 2 === 0;

export function label(value: number): string {
  if (value < 0) return 'negative';
  return \`positive \${value}\`;
}

export function log(message: string): void {
  console.log(message);
}
`;

function project({ tsconfig = true, source = SOURCE } = {}) {
  const root = mkdtempSync(path.join(tmpdir(), 'mutate-ts-'));
  mkdirSync(path.join(root, 'src'));
  writeFileSync(path.join(root, 'src', 'calc.ts'), source);
  writeFileSync(path.join(root, 'package.json'), '{ "name": "calc", "private": true }');
  if (tsconfig) {
    writeFileSync(path.join(root, 'tsconfig.json'), JSON.stringify({ compilerOptions: { target: 'ES2022', strict: true, noEmit: true, lib: ['ES2022', 'DOM'] }, include: ['src'] }));
  }

  return root;
}

const mutant = (spanStart, originalText, replacementText) => ({
  originalText,
  replacementText,
  location: { spanStart, spanLength: originalText.length },
});

test('a removed block stays a block; other mutants put their replacement text in', () => {
  assert.equal(mutatedText(mutant(0, '{ return 1; }', ';')), '{}');
  assert.equal(mutatedText(mutant(0, 'return 1;', ';')), ';');
  assert.equal(mutatedText(mutant(0, 'a + b', 'a - b')), 'a - b');
});

test('applyMutants replaces each span and reports where each replacement ends up', () => {
  const source = 'let x = a + b; let y = c * d;';
  const second = mutant(source.indexOf('c * d'), 'c * d', 'c / d');
  const first = mutant(source.indexOf('a + b'), 'a + b', 'a - b - 0');
  const { text, spans } = applyMutants(source, [second, first]);
  assert.equal(text, 'let x = a - b - 0; let y = c / d;');
  assert.deepEqual(spans[0], [text.indexOf('c / d'), text.indexOf('c / d') + 5]);
  assert.deepEqual(spans[1], [8, 17]);
});

test('batches never put overlapping mutants together and respect the size limit', () => {
  const outer = mutant(0, '{ a + b; c; }', ';');
  const inner = mutant(2, 'a + b', 'a - b');
  const other = mutant(20, 'x', 'y');
  const result = batches([inner, other, outer]);
  assert.equal(result.length, 2);
  for (const batch of result) {
    const spans = batch.map((m) => [m.location.spanStart, m.location.spanStart + m.location.spanLength]).sort((a, b) => a[0] - b[0]);
    for (let i = 1; i < spans.length; i++) assert.ok(spans[i - 1][1] <= spans[i][0], 'overlapping mutants in one batch');
  }

  assert.equal(batches([inner, other], 1).length, 2);
});

test('suspects are the mutants whose span holds an error, else the nearest one', () => {
  const spans = [[10, 20], [30, 40], [50, 60]];
  assert.deepEqual(suspects([{ start: 35 }], spans), [false, true, false]);
  assert.deepEqual(suspects([{ start: 47 }], spans), [false, false, true]);
  assert.deepEqual(suspects([{ start: 12 }, { start: 58 }], spans), [true, false, true]);
});

test('mutants that do not type-check become CompileError with the first error; the rest stay Pending', () => {
  const root = project();
  const { mutants } = analyzeProject(root, ['src/calc.ts']);
  const checker = createTypeScriptChecker(root, { ts });
  const result = checker.check(mutants);
  const rejected = mutants.filter((m) => m.status === 'CompileError');
  assert.equal(result.checked, mutants.length);
  assert.equal(result.rejected, rejected.length);
  assert.equal(result.files, 1);

  // The bodies of add and label must return a value; isEven's arrow must return a boolean.
  const byKind = rejected.map((m) => `${m.mutatorId}:${m.location.startLine}`).sort();
  assert.deepEqual(byKind, ['arrow.to-undefined:5', 'block.removal:1', 'block.removal:7']);
  assert.match(rejected.find((m) => m.mutatorId === 'arrow.to-undefined').statusReason, /^TS2322: Type 'undefined' is not assignable to type 'boolean'/);
  assert.match(rejected.find((m) => m.location.startLine === 1).statusReason, /^TS2355: /);

  // Emptying a void function, or changing a value to another of its type, compiles.
  const kept = mutants.filter((m) => m.status === 'Pending').map((m) => `${m.mutatorId}:${m.location.startLine}`);
  assert.ok(kept.includes('block.removal:12'));
  assert.ok(kept.includes('arith.plus-to-minus:2'));
  assert.ok(kept.includes('string.to-empty:8'));
});

test('batching finds the same compile errors as checking every mutant alone, with fewer checks', () => {
  const root = project();
  const alone = analyzeProject(root, ['src/calc.ts']).mutants;
  const batched = analyzeProject(root, ['src/calc.ts']).mutants;
  const one = createTypeScriptChecker(root, { ts, maxBatch: 1 }).check(alone);
  const many = createTypeScriptChecker(root, { ts }).check(batched);
  assert.deepEqual(batched.map((m) => m.status), alone.map((m) => m.status));
  assert.deepEqual(batched.map((m) => m.statusReason), alone.map((m) => m.statusReason));
  assert.equal(one.checks, alone.length + 1);
  assert.ok(many.checks < one.checks, `${many.checks} checks batched, ${one.checks} alone`);
});

test('errors the original file already has do not reject mutants', () => {
  const root = project({ source: `const broken: number = 'text';\n${SOURCE}` });
  const { mutants } = analyzeProject(root, ['src/calc.ts']);
  createTypeScriptChecker(root, { ts }).check(mutants);
  const rejected = mutants.filter((m) => m.status === 'CompileError').map((m) => m.mutatorId).sort();
  assert.deepEqual(rejected, ['arrow.to-undefined', 'block.removal', 'block.removal']);
});

test('only Pending mutants of TypeScript files are checked', () => {
  const root = project();
  writeFileSync(path.join(root, 'src', 'plain.js'), 'export const f = (a, b) => a + b;\n');
  const { mutants } = analyzeProject(root, ['src/calc.ts', 'src/plain.js']);
  const ignored = mutants.find((m) => m.mutatorId === 'block.removal');
  ignored.status = 'Ignored';
  const result = createTypeScriptChecker(root, { ts }).check(mutants);
  assert.equal(ignored.status, 'Ignored');
  assert.equal(result.skipped, mutants.filter((m) => m.filePath === 'src/plain.js').length);
  assert.equal(result.checked, mutants.filter((m) => m.filePath === 'src/calc.ts').length - 1);
});

test('the checker needs a tsconfig.json and the project\'s own typescript', () => {
  assert.throws(() => createTypeScriptChecker(project({ tsconfig: false }), { ts }), /needs a tsconfig\.json/);
  assert.throws(() => loadTypeScript(project()), /'typescript' is not installed/);
});

test('instrument --checker typescript marks compile errors and reports the checker', () => {
  const root = project();
  // The project's own TypeScript: link the engine's.
  mkdirSync(path.join(root, 'node_modules'));
  symlinkSync(path.dirname(fileURLToPath(import.meta.resolve('typescript/package.json'))), path.join(root, 'node_modules', 'typescript'), 'junction');
  const env = { ...process.env, MUTATE_JS_CORE: 'babel' };
  const output = JSON.parse(execFileSync(process.execPath, [cli, 'instrument', '--root', root, '--checker', 'typescript'], { env }).toString('utf8'));
  assert.equal(output.checker.name, 'typescript');
  assert.equal(output.checker.version, ts.version);
  assert.equal(output.checker.rejected, 3);
  assert.equal(output.mutants.filter((m) => m.status === 'CompileError').length, 3);
  assert.ok(output.checker.durationMs >= output.checker.checkMs);

  const plain = JSON.parse(execFileSync(process.execPath, [cli, 'instrument', '--root', root], { env }).toString('utf8'));
  assert.equal(plain.checker, undefined);
  assert.equal(plain.mutants.filter((m) => m.status === 'CompileError').length, 0);
});
