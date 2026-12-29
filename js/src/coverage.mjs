// Measures which lines, branches and functions of the original code the tests run, as Istanbul counts them (Jest's own
// coverage, Vitest's "istanbul" provider and nyc give the same figures): counters are placed in the code, the project's runner
// runs all tests once, and each counter reports the first time it is reached.
//
// The counters go into the text, so all code stays on its line. A runner serves this code where it otherwise serves the code
// with mutants. Each counter that is reached is written at once to a file of its process in MUTATE_COVERED, so nothing is lost
// when a runner kills its workers; only a browser page has to hand its counters over (karma-client.mjs).
import { createHash } from 'node:crypto';
import { mkdtempSync, readFileSync, readdirSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import * as t from '@babel/types';
import { parseSource } from './instrument.mjs';

export const COUNTERS = '__mutate$c';

/** Placed in front of every file. The counters are shared by all files of a global scope; `hit` runs once for each. */
export const PRELUDE =
  `var ${COUNTERS} = (globalThis.${COUNTERS} ??= (() => { const p = globalThis.process, folder = p?.env?.MUTATE_COVERED, all = []; let fs, to; try { fs = folder ? p.getBuiltinModule('fs') : undefined; to = fs?.openSync(folder + '/' + p.pid + '-' + p.hrtime().join('-'), 'a'); } catch { fs = undefined; } all.hit = (id) => { all[id] = true; try { fs?.writeSync(to, id + ' '); } catch { fs = undefined; } }; return all; })()); `;

const IGNORE = /^\s*(istanbul|[cv]8)\s+ignore\s+(next|if|else|file|start|stop)\b/;
const LISTS = new Set(['Program', 'BlockStatement', 'SwitchCase', 'StaticBlock', 'TSModuleBlock']);
const STATEMENTS = new Set([
  'ExpressionStatement', 'BreakStatement', 'ContinueStatement', 'DebuggerStatement', 'ReturnStatement', 'ThrowStatement', 'TryStatement',
  'IfStatement', 'ForStatement', 'ForInStatement', 'ForOfStatement', 'WhileStatement', 'DoWhileStatement', 'SwitchStatement', 'WithStatement', 'LabeledStatement',
]);

/** A function or class without a name takes that of the variable, field or parameter it is assigned to; a wrapped one would not. */
const takesName = (node) => t.isArrowFunctionExpression(node) || ((t.isFunctionExpression(node) || t.isClassExpression(node)) && !node.id);

/**
 * Places the counters of one file, numbered from `first`. Returns { code, next, lines, branches, functions }: what each counter
 * stands for, as { id, line } with a name for a branch and a function.
 */
export function placeCounters(source, file, first = 0) {
  const ast = parseSource(source, file);
  const insertions = [];
  const found = { lines: [], branches: [], functions: [] };
  let next = first;
  let order = 0;
  /** Opening text goes after what is open already at that place, closing text before it, and all closing text before any opening text. */
  const insert = (at, text, closes = false) => insertions.push({ at, text, closes, order: closes ? -++order : ++order });
  const reach = (kind, entry) => {
    found[kind].push({ id: next, ...entry });
    return `${COUNTERS}[${next}]||${COUNTERS}.hit(${next++})`;
  };

  const ignored = [];
  let start = null;
  for (const comment of ast.comments ?? []) {
    const [, , what] = IGNORE.exec(comment.value) ?? [];
    if (what === 'file') return { code: source, next, ...found };
    if (what === 'start') start ??= comment.start;
    if (what === 'stop' && start !== null) {
      ignored.push([start, comment.end]);
      start = null;
    }
  }

  if (start !== null) ignored.push([start, source.length]);
  const hint = (node) => (node.leadingComments ?? []).map((c) => IGNORE.exec(c.value)?.[2]).findLast((what) => ['next', 'if', 'else'].includes(what));

  const wrap = (node, counter) => {
    insert(node.start, `(${counter}, `);
    insert(node.end, ')', true);
  };
  /** Counts when a statement is entered that is alone after an if, else or loop, or in a list. */
  const enter = (node, counter, parent) => {
    if (LISTS.has(parent.type)) {
      insert(node.start, `${counter};`);
    } else {
      insert(node.start, `{${counter};`);
      insert(node.end, '}', true);
    }
  };
  const into = (node, counter) => {
    if (t.isBlockStatement(node)) {
      const last = node.directives.at(-1);
      insert(last ? last.end : node.start + 1, `${last ? ';' : ''}${counter};`);
    } else {
      insert(node.start, `{${counter};`);
      insert(node.end, '}', true);
    }
  };
  const branch = (node, line, way) => reach('branches', { line, name: `${node.loc.start.line}:${node.loc.start.column}:${way}` });
  const operands = (node) => (t.isLogicalExpression(node) ? [...operands(node.left), ...operands(node.right)] : [node]);

  const visit = (node, parent, line) => {
    if (node.type.startsWith('TSEnum') || node.declare || ignored.some(([from, to]) => from <= node.start && node.end <= to)) return;
    const ignore = hint(node);
    if (ignore === 'next') return;

    if (STATEMENTS.has(node.type) && !(t.isLabeledStatement(parent) && t.isLoop(node))) {
      line = node.loc.start.line;
      enter(node, reach('lines', { line }), parent);
    }

    if (t.isVariableDeclaration(node) && !t.isFor(parent)) {
      // Before the declaration: a counter around the value would take the name of a function from it.
      const place = t.isExportNamedDeclaration(parent) ? parent.start : node.start;
      for (const { init } of node.declarations) {
        if (init) insert(place, `${reach('lines', { line: init.loc.start.line })};`);
      }
    } else if ((t.isClassProperty(node) || t.isClassPrivateProperty(node)) && node.value && !takesName(node.value)) {
      line = node.value.loc.start.line;
      wrap(node.value, reach('lines', { line }));
    } else if (t.isFunction(node) && node.body) {
      const name = node.id?.name ?? node.key?.name ?? node.key?.id?.name ?? 'function';
      const counter = reach('functions', { line: node.loc.start.line, inline: node.loc.start.line === node.loc.end.line, name: `${name}:${node.loc.start.line}:${node.loc.start.column}` });
      if (t.isBlockStatement(node.body)) {
        into(node.body, counter);
      } else {
        line = node.body.loc.start.line;
        wrap(node.body, `${counter}, ${reach('lines', { line })}`);
      }
    } else if (t.isIfStatement(node)) {
      if (ignore !== 'else') {
        const counter = branch(node, line, 'else');
        if (node.alternate) into(node.alternate, counter);
        else insert(node.end, ` else {${counter};}`, true); // Before the consequent's own closing text, to come after it.
      }

      if (ignore !== 'if') into(node.consequent, branch(node, line, 'if'));
    } else if (t.isConditionalExpression(node)) {
      wrap(node.consequent, branch(node, line, 'if'));
      wrap(node.alternate, branch(node, line, 'else'));
    } else if (t.isLogicalExpression(node) && !t.isLogicalExpression(parent)) {
      operands(node).forEach((operand, i) => hint(operand) === 'next' || wrap(operand, branch(node, line, i)));
    } else if (t.isSwitchCase(node)) {
      // After the colon, which is the first one behind the test.
      const colon = ast.tokens.find((token) => token.start >= (node.test?.end ?? node.start) && token.type.label === ':');
      insert(colon.end, `${branch(node, line, 'case')};`);
    } else if (t.isAssignmentPattern(node) && !takesName(node.right)) {
      wrap(node.right, branch(node, line, 'default'));
    }

    for (const key of t.VISITOR_KEYS[node.type] ?? []) {
      for (const child of [node[key]].flat()) {
        if (!child || (ignore === 'if' && key === 'consequent') || (ignore === 'else' && key === 'alternate')) continue;
        visit(child, node, line);
      }
    }
  };
  visit(ast.program, ast, 1);

  const directive = ast.program.directives.at(-1);
  insert(directive?.end ?? ast.program.interpreter?.end ?? 0, `${directive ? ';' : ast.program.interpreter ? '\n' : ''}${PRELUDE}`);
  const prelude = insertions.pop();
  insertions.sort((a, b) => a.at - b.at || b.closes - a.closes || a.order - b.order);
  const before = insertions.findIndex((i) => i.at >= prelude.at);
  insertions.splice(before < 0 ? insertions.length : before, 0, prelude);
  let code = '';
  let copied = 0;
  for (const { at, text } of insertions) {
    code += source.slice(copied, at) + text;
    copied = at;
  }

  return { code: code + source.slice(copied), next, ...found };
}

/** The files with their counters, in the form of analyzeProject, and what to make of the counters that were reached. */
export function countersOf(root, files) {
  const analyses = new Map();
  const errors = [];
  const measured = new Map();
  const hash = createHash('sha256');
  let next = 0;
  for (const file of files) {
    try {
      const placed = placeCounters(readFileSync(path.resolve(root, file), 'utf8'), file, next);
      next = placed.next;
      analyses.set(path.resolve(root, file), { code: placed.code });
      measured.set(file, placed);
      hash.update(placed.code);
    } catch (error) {
      errors.push(`${file}: ${error.message}`);
    }
  }

  const result = (reached) => {
    const all = {};
    for (const [file, { lines, branches, functions }] of measured) {
      const ran = new Map();
      for (const { id, line } of lines) ran.set(line, ran.get(line) || reached.has(id));
      if (lines.length + functions.length === 0) continue;
      all[file] = {
        lines: [...ran].map(([line, covered]) => [line, Number(covered)]),
        branches: branches.map(({ id, line, name }) => [name, line, Number(reached.has(id))]),
        methods: functions.map(({ id, name }) => [name, Number(reached.has(id))]),
        // The line around a function that is within it runs without the function.
        parts: functions.filter((f) => f.inline).map(({ id, line, name }) => [name, line, Number(reached.has(id))]),
      };
    }

    return all;
  };
  return { project: { mutants: [], analyses, errors, salt: hash.digest('hex') }, count: next, result };
}

/** Runs all tests once over the files with counters; `start` starts the project's runner. The answer is what CodeCoverage.Parse reads. */
export async function measureCoverage({ root, files, start }) {
  const { project, count, result } = countersOf(root, files);
  const folder = mkdtempSync(path.join(tmpdir(), 'mutate-coverage-'));
  process.env.MUTATE_COVERED = folder;
  try {
    const runner = await start(project);
    try {
      await runner.handle({ cmd: 'coverage' });
    } finally {
      await runner.handle({ cmd: 'exit' });
    }

    const reached = new Set();
    for (const name of readdirSync(folder)) {
      for (const id of readFileSync(path.join(folder, name), 'utf8').split(' ')) if (id) reached.add(Number(id));
    }

    if (reached.size === 0 && count > 0) {
      return { note: 'The tests ran none of the code where it can be measured (a browser other than through Karma, or a build that is not made anew).', files: {} };
    }

    return { ...(project.errors.length > 0 ? { note: `Left out: ${project.errors.join('; ')}` } : {}), files: result(reached) };
  } finally {
    delete process.env.MUTATE_COVERED;
    rmSync(folder, { recursive: true, force: true, maxRetries: 3 });
  }
}
