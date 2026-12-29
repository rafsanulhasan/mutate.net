// The counters of lines, branches and functions: where they are placed, that the code still does the same, and what a run gives.
import { after, before, describe, test } from 'node:test';
import assert from 'node:assert/strict';
import { mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import vm from 'node:vm';
import { COUNTERS, PRELUDE, countersOf, measureCoverage, placeCounters } from '../src/coverage.mjs';
import { startCommandRunner } from '../src/process-runner.mjs';

/** Runs code with its counters, which must give the same value as without; the lines, branches and functions that did not run, and how many there are. */
function run(source, file = 'a.js') {
  const placed = placeCounters(source, file);
  const reached = new Set();
  const counters = [];
  counters.hit = (id) => { counters[id] = true; reached.add(id); };
  const value = vm.runInNewContext(placed.code, { [COUNTERS]: counters });
  assert.deepEqual(JSON.stringify(value), JSON.stringify(vm.runInNewContext(source, {})), placed.code);
  const missed = (kind) => placed[kind].filter((c) => !reached.has(c.id)).map((c) => c.name);
  const ran = new Set(placed.lines.filter((c) => reached.has(c.id)).map((c) => c.line));
  return {
    lines: [...new Set(placed.lines.map((c) => c.line))].filter((line) => !ran.has(line)), branches: missed('branches'), functions: missed('functions'),
    total: [new Set(placed.lines.map((c) => c.line)).size, placed.branches.length, placed.functions.length],
  };
}

const cases = [
  ['an if without else', 'let a = 1;\nif (a === 1) a = 2;\na;', { lines: [], branches: ['2:0:else'], total: [3, 2, 0] }],
  ['an else that runs', 'let a = 1;\nif (a > 1) { a = 2; }\nelse a = 3;\na;', { lines: [], branches: ['2:0:if'], total: [4, 2, 0] }],
  ['else if', 'let a = 3;\nif (a === 1) a = 2;\nelse if (a === 3) a = 4;\nelse a = 5;\na;', { lines: [4], branches: ['3:5:else', '2:0:if'], total: [5, 4, 0] }],
  ['if in if, without braces', 'let a = 1;\nif (a) if (a > 1) a = 2; else a = 3;\na;', { lines: [], branches: ['2:0:else', '2:7:if'], total: [3, 4, 0] }],
  ['a conditional', 'const a = true ? 1 : 2;\na;', { lines: [], branches: ['1:10:else'], total: [2, 2, 0] }],
  ['logical operators of one expression', 'const a = 1 && 0 || 3 || 4;\na;', { lines: [], branches: ['1:10:3'], total: [2, 4, 0] }],
  ['a switch', "let a = 'x';\nswitch (a ? 'b:' : 'c') {\n  case 'b:': a = 1;\n  case 'c': a += 1; break;\n  default:\n    a = 9;\n}\na;", { lines: [6], branches: ['2:8:else', '5:2:case'], total: [6, 5, 0] }],
  ['a default value', 'function f(a = 1, b = 2) { return a + b; }\nf(3);', { lines: [], branches: ['1:11:default'], total: [2, 2, 1] }],
  ['functions of every kind', 'const o = { m() { return 1; }, get g() { return 2; }, f: function () { return 3; }, a: () => 4 };\nclass C { constructor() { this.x = 1; }\n  s() { return 5; }\n  #p = 6;\n  static t = 7; }\n[o.m(), o.g, new C().x];',
    { lines: [3], branches: [], total: [6, 0, 6] }],
  ['names that functions get', "const a = () => 1, b = class {}, c = function () {};\nlet { d = () => 2 } = {};\n[a.name, b.name, c.name, d.name];", { lines: [], branches: [], total: [3, 0, 3] }],
  ['loops and labels', 'let n = 0;\nouter: for (let i = 0; i < 3; i++) for (const x of [1, 2]) { if (x === 2) continue outer; n++; }\nwhile (n < 5) n++;\ndo n++; while (n < 9);\nn;', { lines: [], branches: [], total: [5, 2, 0] }],
  ['a directive', "function f() { 'use strict'; return this === undefined; }\nf();", { lines: [], branches: [], total: [2, 0, 1] }],
  ['an exception', 'let a = 0;\ntry { throw 1;\n  a = 5;\n} catch { a = 2; } finally { a++; }\na;', { lines: [3], branches: [], total: [5, 0, 0] }],
];

describe('counters', () => {
  for (const [name, source, expected] of cases) {
    test(name, () => {
      const result = run(source);
      assert.deepEqual({ lines: result.lines, branches: result.branches.toSorted(), total: result.total }, { lines: expected.lines, branches: expected.branches.toSorted(), total: expected.total });
    });
  }

  test('functions that nobody calls', () => {
    assert.deepEqual(run('function a() {}\nconst b = () => 1;\nclass C { m() {} }\na();').functions, ['function:2:10', 'm:3:10']);
  });

  test('what a comment leaves out', () => {
    assert.deepEqual(run('/* istanbul ignore next */\nfunction a() { return 1; }\nlet b = 1;\nb;').total, [2, 0, 0]);
    assert.deepEqual(run('let a = 1;\n/* c8 ignore start */\nif (a > 1) a = 2;\n/* c8 ignore stop */\na;').total, [2, 0, 0]);
    assert.deepEqual(run('let a = 1;\n/* v8 ignore start */\na = 3;\na;').total, [1, 0, 0]);
    assert.deepEqual(run('let a = 1;\n/* istanbul ignore if */\nif (a > 1) a = 2;\na;').branches, []);
    assert.deepEqual(run('let a = 2;\n/* istanbul ignore else */\nif (a > 1) a = 2;\na;').branches, []);
    const whole = placeCounters('/* istanbul ignore file */\nlet a = 1;', 'a.js');
    assert.deepEqual([whole.code, whole.next, whole.lines], ['/* istanbul ignore file */\nlet a = 1;', 0, []]);
  });

  test('the first line stays where it has to be', () => {
    assert.ok(placeCounters('#!/usr/bin/env node\nlet a = 1;', 'a.js').code.startsWith(`#!/usr/bin/env node\n${PRELUDE}`));
    assert.ok(placeCounters("'use strict';\nlet a = 1;", 'a.js').code.startsWith("'use strict';" + `;${PRELUDE}`));
    assert.ok(placeCounters('let a = 1;', 'a.js').code.startsWith(PRELUDE));
  });

  test('types are no code', () => {
    const { lines, functions, code } = placeCounters('declare function f(): void;\ninterface I { a: number }\nenum E { A = 1 }\nexport const x: number = 1;\nabstract class C { abstract m(): void; }\n', 'a.ts');
    assert.deepEqual([lines.map((l) => l.line), functions], [[4], []]);
    assert.ok(code.includes('enum E { A = 1 }'));
  });
});

describe('a run', () => {
  let root;
  before(() => {
    root = mkdtempSync(path.join(tmpdir(), 'mutate-js-coverage-'));
    writeFileSync(path.join(root, 'package.json'), '{}');
    writeFileSync(path.join(root, 'a.js'), 'exports.add = (a, b) => a + b;\nexports.pick = (a) => {\n  return a ? 1 : 2;\n};\n');
    writeFileSync(path.join(root, 'b.js'), 'let x = 1;\n');
    writeFileSync(path.join(root, 'bad.js'), 'let = = 1;\n');
    writeFileSync(path.join(root, 'test.js'), "const a = require('./a.js');\nif (a.add(1, 2) !== 3 || a.pick(true) !== 1) process.exit(1);\n");
  });
  after(() => rmSync(root, { recursive: true, force: true }));

  const measure = (files, command) => measureCoverage({ root, files, start: (project) => startCommandRunner({ root, command, project }) });

  test('gives each file its lines, branches and functions, also of files no test loads', async () => {
    const { files, note } = await measure(['a.js', 'b.js'], 'node test.js');
    assert.equal(note, undefined);
    assert.deepEqual(files['a.js'].lines, [[1, 1], [2, 1], [3, 1]]);
    assert.deepEqual(files['a.js'].branches.map(([, line, ran]) => [line, ran]), [[3, 1], [3, 0]]);
    assert.deepEqual(files['a.js'].methods.map(([, ran]) => ran), [1, 1]);
    assert.deepEqual(files['b.js'], { lines: [[1, 0]], branches: [], methods: [], parts: [] });
    assert.deepEqual(files['a.js'].parts, [['function:1:14', 1, 1]]);
    assert.equal(process.env.MUTATE_COVERED, undefined);
  });

  test('tells a function within a line that nobody calls', async () => {
    writeFileSync(path.join(root, 'c.js'), 'const never = () => 1, once = () => 2;\nonce([].map((n) => n + 1));\n');
    const { files } = await measure(['c.js'], 'node c.js');
    assert.deepEqual(files['c.js'].lines, [[1, 1], [2, 1]]);
    assert.deepEqual(files['c.js'].parts.map(([, line, ran]) => [line, ran]), [[1, 0], [1, 1], [2, 0]]);
  });

  test('says when no counter was reached', async () => {
    const { files, note } = await measure(['a.js'], 'node -e 0');
    assert.deepEqual(files, {});
    assert.match(note, /ran none of the code/);
  });

  test('names a file that cannot be read', () => {
    assert.match(countersOf(root, ['bad.js']).project.errors.join(), /bad\.js/);
  });
});
