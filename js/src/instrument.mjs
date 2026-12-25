// Generates mutants for JavaScript/TypeScript files and places all of them in the code at once (mutant schemata):
// an expression becomes (__mutate$.is(3) ? a - b : __mutate$.is(4) ? ... : a + b), a removed statement becomes
// if (!__mutate$.is(5)) { call(); }. Only the active mutant's branch runs, so one transform serves every mutant.
import { createHash } from 'node:crypto';
import { parse } from '@babel/parser';
import traverseModule from '@babel/traverse';
import generateModule from '@babel/generator';
import * as t from '@babel/types';
import { expressionMutations, statementMutations, catalog } from './mutators.mjs';
import { rxjsNames, rxjsPrelude } from './rxjs.mjs';
import { runsOnce } from './store.mjs';

const traverse = traverseModule.default ?? traverseModule;
const generate = generateModule.default ?? generateModule;

export const RUNTIME_NAME = '__mutate$';

/**
 * The runtime switch, prepended to every instrumented file. It is shared through globalThis so every module in a
 * worker sees the same active mutant; the Vitest setup file sets it before each test file runs.
 *
 * When nothing has set it (the command runner), it takes the active mutant from the environment. With MUTATE_COUNTS
 * naming a folder it also counts: without MUTATE_HIT_LIMIT how often each mutant is reached, as "id count " at each
 * power of two from 8 on, so a process that is killed loses less than half; with it the active mutant's hits, and past
 * the limit it leaves a file named "limit" there and throws. getBuiltinModule (Node.js 20.16 and 22.3 on) needs no
 * import a bundler could trip over; without it, or in a browser, nothing is counted and nothing is stopped.
 */
export const RUNTIME_PRELUDE =
  "var __mutate$ = (globalThis.__mutate$ ??= (() => { const p = globalThis.process, e = p?.env ?? {}, number = (v) => Number(v ?? 0) || 0, limit = number(e.MUTATE_HIT_LIMIT), folder = e.MUTATE_COUNTS, counts = new Map(); let fs = folder ? p.getBuiltinModule?.('fs') : undefined; const file = p?.pid + '-' + p?.hrtime?.().join('-'), write = (name, text) => { try { fs.appendFileSync(folder + '/' + name, text); return true; } catch { fs = undefined; return false; } }; const s = { active: number(e.MUTATE_ACTIVE_MUTANT), is(id) { if (fs && (limit === 0 || id === s.active)) { const n = (counts.get(id) ?? 0) + 1; counts.set(id, n); if (limit === 0) { if (n > 7 && (n & (n - 1)) === 0) write(file, id + ' ' + n + ' '); } else if (n > limit && write('limit', '')) throw new Error('mutate.net: the active mutant ran more often than its hit limit allows (likely an endless loop).'); } return id === s.active; } }; return s; })());\n";

const SUPPRESS = /^\s*mutate-disable-next-line(?:\s+([^-]*?))?\s*(?:--.*)?$/;

/** Parses a file the way the project would compile it: TypeScript for .ts/.tsx/.mts/.cts, JSX for .jsx/.tsx. */
export function parseSource(code, filePath) {
  const typescript = /\.(c|m)?tsx?$/i.test(filePath);
  const jsx = /\.(j|t)sx$/i.test(filePath) || /\.js$/i.test(filePath);
  const plugins = [];
  if (typescript) plugins.push(['typescript', { dts: false }]);
  if (jsx) plugins.push('jsx');
  plugins.push('decorators', 'explicitResourceManagement', 'importAttributes');
  return parse(code, {
    sourceType: 'unambiguous',
    sourceFilename: filePath,
    tokens: true,
    errorRecovery: false,
    createParenthesizedExpressions: false,
    plugins,
  });
}

function matches(pattern, id) {
  if (pattern === '*' || pattern === id) return true;
  if (pattern.endsWith('.*')) return id.startsWith(pattern.slice(0, -1));
  return false;
}

/** Lines whose mutants a `// mutate-disable-next-line [ids]` comment switches off, with the patterns it names. */
function suppressions(ast) {
  const byLine = new Map();
  for (const comment of ast.comments ?? []) {
    const match = SUPPRESS.exec(comment.value);
    if (match) {
      const patterns = (match[1] ?? '').split(/[\s,]+/).filter(Boolean);
      byLine.set(comment.loc.end.line + 1, patterns.length ? patterns : ['*']);
    }
  }

  return byLine;
}

const TS_EXPRESSION_WRAPPERS = new Set(['TSAsExpression', 'TSSatisfiesExpression', 'TSNonNullExpression', 'TSTypeAssertion', 'TSInstantiationExpression']);

/** True where wrapping the node in a conditional would not compile or would change something other than a value. */
function cannotPlace(path) {
  const { node, parent, key } = path;
  if (!parent) return true;
  if (key === 'callee' || key === 'tag' || (t.isTaggedTemplateExpression(parent) && key === 'quasi')) return true;
  if ((key === 'left' && (t.isAssignmentExpression(parent) || t.isForInStatement(parent) || t.isForOfStatement(parent))) || t.isUpdateExpression(parent)) return true;
  if (t.isUnaryExpression(parent, { operator: 'delete' })) return true;
  if (key === 'key' && !parent.computed) return true;
  if (t.isJSXAttribute(parent) || t.isJSXElement(parent) || t.isJSXFragment(parent)) return true;
  if (t.isImportDeclaration(parent) || t.isExportNamedDeclaration(parent) || t.isExportAllDeclaration(parent) || t.isImportExpression(parent) || t.isImportAttribute(parent)) return true;
  if (t.isStringLiteral(node) && t.isCallExpression(parent) && (t.isIdentifier(parent.callee, { name: 'require' }) || t.isImport(parent.callee))) return true;
  // Inside an optional chain the link must stay a member/call, or the short-circuit breaks.
  if ((t.isOptionalMemberExpression(parent) || t.isOptionalCallExpression(parent)) && (key === 'object' || key === 'callee')) return true;
  if (t.isPattern(node) || t.isLVal(node) && path.parentPath?.isPattern?.()) return true;

  for (let p = path.parentPath; p; p = p.parentPath) {
    const type = p.node.type;
    if (type.startsWith('TS') && !TS_EXPRESSION_WRAPPERS.has(type)) return true;
    if (type === 'Decorator') return true;
    if (p.isFunction() || p.isProgram()) break;
  }

  // Enum members must stay constant; decorators are checked above; type positions were skipped.
  for (let p = path.parentPath; p; p = p.parentPath) {
    if (p.node.type === 'TSEnumMember') return true;
    if (p.isProgram()) break;
  }

  return false;
}

/** The member path (Class.method or function name) and token range a mutant's key is computed from. */
function enclosingMember(path) {
  const names = [];
  let member = null;
  for (let p = path.parentPath; p; p = p.parentPath) {
    const n = p.node;
    if (!member && (p.isFunction() || p.isClassProperty?.() || p.isClassPrivateProperty?.() || p.isVariableDeclarator())) {
      member = n;
    }

    if (p.isClass() || p.isFunction() || p.isVariableDeclarator() || p.isObjectProperty() || p.isClassProperty?.()) {
      const id = n.id ?? n.key;
      if (id && (t.isIdentifier(id) || t.isPrivateName(id) || t.isStringLiteral(id))) {
        names.unshift(t.isPrivateName(id) ? '#' + id.id.name : (id.name ?? id.value));
      }
    }
  }

  return { member: member ?? path.scope.getProgramParent().path.node, memberPath: names.join('.') };
}

function keyFor(filePath, tokens, mutation) {
  const { member, memberPath } = mutation;
  const inMember = tokens.filter((tok) => tok.start >= member.start && tok.end <= member.end);
  const content = createHash('sha256');
  for (const tok of inMember) content.update(String(tok.value ?? tok.type?.label ?? '') + '\u0001');
  const contentHash = content.digest('hex').slice(0, 16);
  const first = inMember.findIndex((tok) => tok.start >= mutation.node.start);
  const count = inMember.filter((tok) => tok.start >= mutation.node.start && tok.end <= mutation.node.end).length;
  const hash = createHash('sha256');
  for (const part of [filePath, memberPath, contentHash, mutation.id, String(first), String(count)]) {
    hash.update(String(part.length) + ':' + part);
  }

  return hash.digest('hex').slice(0, 32);
}

function printNode(node) {
  return generate(node, { comments: false, compact: false }).code.replace(/\s+/g, ' ').trim();
}

/**
 * Finds the mutants in one file. Returns the parsed AST and the mutations in source order, each with its original
 * and replacement text, location and stable key. Nothing is changed yet.
 */
export function analyze(code, filePath, options = {}) {
  const enabled = options.enabled ?? (() => true);
  const ast = parseSource(code, filePath);
  const suppressed = suppressions(ast);
  const rxjs = rxjsNames(ast.program);
  const mutations = [];

  const visit = (path, list, kind) => {
    for (const m of list) {
      if (!enabled(m.id)) continue;
      const node = path.node;
      const line = node.loc.start.line;
      const patterns = suppressed.get(line);
      const replacementNode = m.replacement(node);
      mutations.push({
        ...enclosingMember(path),
        id: m.id,
        kind,
        node,
        replacement: m.replacement,
        suppressed: patterns ? patterns.some((p) => matches(p, m.id)) : false,
        originalText: code.slice(node.start, node.end),
        runsOnce: runsOnce(path),
        replacementText: m.text ?? (t.isEmptyStatement(replacementNode) ? ';' : printNode(replacementNode)),
        location: {
          startLine: node.loc.start.line,
          startColumn: node.loc.start.column + 1,
          endLine: node.loc.end.line,
          endColumn: node.loc.end.column + 1,
          spanStart: node.start,
          spanLength: node.end - node.start,
        },
      });
    }
  };

  traverse(ast, {
    enter(path) {
      if (path.isExpression() && !path.isTSAsExpression?.() && !cannotPlace(path)) {
        visit(path, expressionMutations(path, rxjs), 'expression');
      } else if (path.isStatement()) {
        visit(path, statementMutations(path), 'statement');
      }
    },
  });

  for (const m of mutations) m.key = keyFor(filePath, ast.tokens ?? [], m);
  return { ast, mutations, rxjs };
}

/**
 * Places every non-suppressed mutation of `analysis` in its AST, using `idOf(mutation)` for the runtime id, and
 * returns the instrumented code with the runtime prelude. Lines are kept where possible so stack traces still point
 * at the right line.
 */
export function place(analysis, idOf) {
  const { ast, mutations, rxjs } = analysis;
  const byNode = new Map();
  for (const m of mutations) {
    if (m.suppressed) continue;
    if (!byNode.has(m.node)) byNode.set(m.node, []);
    byNode.get(m.node).push(m);
  }

  const done = new WeakSet();
  traverse(ast, {
    exit(path) {
      const node = path.node;
      const list = byNode.get(node);
      if (!list || done.has(node)) return;
      done.add(node);
      const is = (id) => t.callExpression(t.memberExpression(t.identifier(RUNTIME_NAME), t.identifier('is')), [t.numericLiteral(id)]);
      if (list[0].kind === 'statement') {
        const guard = list.slice(1).reduce((test, m) => t.logicalExpression('||', test, is(idOf(m))), is(idOf(list[0])));
        const keep = t.ifStatement(t.unaryExpression('!', guard), t.blockStatement([node]));
        // A removed body stays a block: a function, try, catch or finally body must be one.
        path.replaceWith(t.isBlockStatement(node) ? t.blockStatement([keep]) : keep);
      } else {
        let expression = node;
        for (let i = list.length - 1; i >= 0; i--) {
          expression = t.conditionalExpression(is(idOf(list[i])), list[i].replacement(node), expression);
        }

        path.replaceWith(t.parenthesizedExpression(expression));
      }

      path.skip();
    },
  });

  // After any directives ("use strict" must stay first), so strictness is unchanged.
  const used = mutations.filter((m) => !m.suppressed && m.id.startsWith('rx.')).map((m) => m.replacementText).join('\n');
  const prelude = parse(RUNTIME_PRELUDE + rxjsPrelude(rxjs, used), { sourceType: 'module' }).program.body;
  ast.program.body.unshift(...prelude);
  return generate(ast, { retainLines: true, comments: true }).code;
}

export { catalog };
