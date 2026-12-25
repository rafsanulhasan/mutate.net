// Mutators for JavaScript and TypeScript. Each one looks at a Babel node and returns the mutated
// replacements: { id, description, replacement(node) }. A replacement builds a new node from a clone of the
// original, so it can be applied both to the untouched node (for the report text) and to the instrumented
// node (whose children already hold their own schemata).
import * as t from '@babel/types';
import { mutatePattern, quoteString, regexCatalog } from './regex.mjs';
import { isRxjsNamespace, observerMutations, rxjsCallMutations, rxjsCatalog } from './rxjs.mjs';
import { storeCatalog, storeMutations } from './store.mjs';

const binarySwaps = {
  '+': [['arith.plus-to-minus', '-']],
  '-': [['arith.minus-to-plus', '+']],
  '*': [['arith.mul-to-div', '/']],
  '/': [['arith.div-to-mul', '*']],
  '%': [['arith.mod-to-mul', '*']],
  '<': [['rel.lt-to-le', '<='], ['rel.lt-to-ge', '>=']],
  '<=': [['rel.le-to-lt', '<'], ['rel.le-to-gt', '>']],
  '>': [['rel.gt-to-ge', '>='], ['rel.gt-to-le', '<=']],
  '>=': [['rel.ge-to-gt', '>'], ['rel.ge-to-lt', '<']],
  '===': [['eq.strict-eq-to-ne', '!==']],
  '!==': [['eq.strict-ne-to-eq', '===']],
  '==': [['eq.eq-to-ne', '!=']],
  '!=': [['eq.ne-to-eq', '==']],
  '&': [['bit.and-to-or', '|']],
  '|': [['bit.or-to-and', '&']],
  '^': [['bit.xor-to-and', '&']],
  '<<': [['bit.shl-to-shr', '>>']],
  '>>': [['bit.shr-to-shl', '<<']],
};

const logicalSwaps = {
  '&&': [['logic.and-to-or', '||']],
  '||': [['logic.or-to-and', '&&']],
  '??': [['logic.coalesce-to-and', '&&']],
};

const assignmentSwaps = {
  '+=': [['assign.add-to-sub', '-=']],
  '-=': [['assign.sub-to-add', '+=']],
  '*=': [['assign.mul-to-div', '/=']],
  '/=': [['assign.div-to-mul', '*=']],
  '%=': [['assign.mod-to-mul', '*=']],
  '&&=': [['assign.and-to-or', '||=']],
  '||=': [['assign.or-to-and', '&&=']],
  '??=': [['assign.coalesce-to-and', '&&=']],
};

const methodSwaps = {
  some: 'every', every: 'some',
  startsWith: 'endsWith', endsWith: 'startsWith',
  toUpperCase: 'toLowerCase', toLowerCase: 'toUpperCase',
  toLocaleUpperCase: 'toLocaleLowerCase', toLocaleLowerCase: 'toLocaleUpperCase',
  trimStart: 'trimEnd', trimEnd: 'trimStart',
  min: 'max', max: 'min',
  indexOf: 'lastIndexOf', lastIndexOf: 'indexOf',
  find: 'findLast', findLast: 'find', findIndex: 'findLastIndex', findLastIndex: 'findIndex',
  at: 'slice',
};

/** Methods whose call can be dropped, leaving the receiver: xs.sort() to xs. */
const removableMethods = new Set(['filter', 'reverse', 'sort', 'slice', 'trim', 'substring', 'substr']);

const booleanOperators = new Set(['==', '!=', '===', '!==', '<', '<=', '>', '>=']);

const clone = (node) => t.cloneNode(node, true, true);

/** Every mutator id with its description, for `list-mutators` and validation. */
export const catalog = [
  ...Object.entries(binarySwaps).flatMap(([op, list]) => list.map(([id, to]) => ({ id, description: `${op} to ${to}` }))),
  ...Object.entries(logicalSwaps).flatMap(([op, list]) => list.map(([id, to]) => ({ id, description: `${op} to ${to}` }))),
  ...Object.entries(assignmentSwaps).flatMap(([op, list]) => list.map(([id, to]) => ({ id, description: `${op} to ${to}` }))),
  { id: 'unary.not-removal', description: '!x to x' },
  { id: 'unary.negate-removal', description: '-x to x' },
  { id: 'unary.bitwise-not-removal', description: '~x to x' },
  { id: 'update.inc-to-dec', description: '++ to --' },
  { id: 'update.dec-to-inc', description: '-- to ++' },
  { id: 'bool.true-to-false', description: 'true to false' },
  { id: 'bool.false-to-true', description: 'false to true' },
  { id: 'cond.to-true', description: 'condition to true' },
  { id: 'cond.to-false', description: 'condition to false' },
  { id: 'string.to-empty', description: '"text" to ""' },
  { id: 'string.empty-to-text', description: '"" to "mutate.net"' },
  { id: 'string.template-to-empty', description: '`text` to ``' },
  { id: 'unary.plus-to-minus', description: '+x to -x' },
  { id: 'array.to-empty', description: '[a, b] to []' },
  { id: 'array.empty-to-filled', description: '[] to ["mutate.net"]' },
  { id: 'object.to-empty', description: '{ a: 1 } to {}' },
  { id: 'optional.removal', description: 'a?.b to a.b' },
  { id: 'arrow.to-undefined', description: '() => x to () => undefined' },
  { id: 'method.swap', description: 'some/every, startsWith/endsWith, min/max, ... swapped' },
  { id: 'method.filter-removal', description: 'xs.filter(f) to xs' },
  { id: 'method.removal', description: 'xs.sort(), s.trim(), xs.slice(1), ... to the receiver' },
  { id: 'statement.call-removal', description: 'remove a call statement' },
  { id: 'statement.expression-removal', description: 'remove an assignment or increment statement' },
  { id: 'statement.jump-removal', description: 'remove return;, throw, break or continue' },
  { id: 'block.removal', description: 'empty a function, if, else, loop or try body' },
  ...regexCatalog,
  ...storeCatalog,
  ...rxjsCatalog,
];

/**
 * Mutations for an expression node. `path` gives the context (parent, key) so mutators can skip places where a
 * change would not compile or would change only a type. `rxjs` holds the file's names for RxJS (rxjsNames), if any.
 */
export function expressionMutations(path, rxjs = null) {
  const node = path.node;
  const out = [];
  switch (node.type) {
    case 'BinaryExpression':
      for (const [id, op] of binarySwaps[node.operator] ?? []) {
        out.push({ id, replacement: (n) => ({ ...clone(n), operator: op }) });
      }
      break;
    case 'LogicalExpression':
      for (const [id, op] of logicalSwaps[node.operator] ?? []) {
        out.push({ id, replacement: (n) => ({ ...clone(n), operator: op }) });
      }
      break;
    case 'AssignmentExpression':
      for (const [id, op] of assignmentSwaps[node.operator] ?? []) {
        out.push({ id, replacement: (n) => ({ ...clone(n), operator: op }) });
      }
      break;
    case 'UnaryExpression':
      if (node.operator === '!') out.push({ id: 'unary.not-removal', replacement: (n) => clone(n.argument) });
      if (node.operator === '-' && !t.isNumericLiteral(node.argument) && !t.isBigIntLiteral(node.argument)) {
        out.push({ id: 'unary.negate-removal', replacement: (n) => clone(n.argument) });
      }
      if (node.operator === '~') out.push({ id: 'unary.bitwise-not-removal', replacement: (n) => clone(n.argument) });
      if (node.operator === '+') out.push({ id: 'unary.plus-to-minus', replacement: (n) => ({ ...clone(n), operator: '-' }) });
      break;
    case 'UpdateExpression':
      out.push({
        id: node.operator === '++' ? 'update.inc-to-dec' : 'update.dec-to-inc',
        replacement: (n) => ({ ...clone(n), operator: n.operator === '++' ? '--' : '++' }),
      });
      break;
    case 'BooleanLiteral':
      out.push({ id: node.value ? 'bool.true-to-false' : 'bool.false-to-true', replacement: (n) => t.booleanLiteral(!n.value) });
      break;
    case 'StringLiteral':
      if (node.value.length > 0) out.push({ id: 'string.to-empty', replacement: () => t.stringLiteral('') });
      else out.push({ id: 'string.empty-to-text', replacement: () => t.stringLiteral('mutate.net') });
      out.push(...regexPatternMutations(path));
      break;
    case 'RegExpLiteral':
      for (const m of mutatePattern(node.pattern, node.flags, true)) {
        out.push({ id: m.id, replacement: () => t.regExpLiteral(m.pattern, node.flags) });
      }
      break;
    case 'TemplateLiteral':
      if (node.quasis.some((q) => q.value.raw.length > 0) || node.expressions.length > 0) {
        out.push({ id: 'string.template-to-empty', replacement: () => t.templateLiteral([t.templateElement({ raw: '', cooked: '' }, true)], []) });
      }
      break;
    case 'ArrayExpression':
      if (node.elements.length > 0) out.push({ id: 'array.to-empty', replacement: () => t.arrayExpression([]) });
      else out.push({ id: 'array.empty-to-filled', replacement: () => t.arrayExpression([t.stringLiteral('mutate.net')]) });
      break;
    case 'ObjectExpression':
      if (node.properties.length > 0) out.push({ id: 'object.to-empty', replacement: () => t.objectExpression([]) });
      out.push(...observerMutations(node, path.parent));
      break;
    case 'OptionalMemberExpression':
      out.push(...optionalMutations(node));
      break;
    case 'CallExpression':
    case 'OptionalCallExpression': {
      if (node.type === 'OptionalCallExpression') out.push(...optionalMutations(node));
      const callee = node.callee;
      out.push(...rxjsCallMutations(rxjs, node));
      const isMember = !isRxjsNamespace(rxjs, callee.object) && (t.isMemberExpression(callee) || t.isOptionalMemberExpression(callee));
      if (isMember && !callee.computed && t.isIdentifier(callee.property)) {
        const name = callee.property.name;
        const swap = Object.hasOwn(methodSwaps, name) ? methodSwaps[name] : undefined;
        const isMath = t.isIdentifier(callee.object, { name: 'Math' });
        if (swap && (name !== 'min' && name !== 'max' || isMath) && (name !== 'at' || node.arguments.length === 1)) {
          if (name !== 'at') {
            out.push({
              id: 'method.swap',
              replacement: (n) => {
                const c = clone(n);
                c.callee.property = t.identifier(swap);
                return c;
              },
            });
          }
        }
        if (removableMethods.has(name) && node.type === 'CallExpression' && !t.isSuper(callee.object)) {
          out.push({ id: name === 'filter' ? 'method.filter-removal' : 'method.removal', replacement: (n) => clone(n.callee.object) });
        }
      }
      break;
    }
    default:
      break;
  }

  // A condition that decides control flow can be forced either way.
  const parent = path.parent;
  const isTest = (t.isIfStatement(parent) || t.isWhileStatement(parent) || t.isDoWhileStatement(parent)
    || t.isForStatement(parent) || t.isConditionalExpression(parent)) && path.key === 'test';
  // So can a comparison or a logical expression anywhere else.
  const isBoolean = (t.isBinaryExpression(node) && booleanOperators.has(node.operator))
    || (t.isLogicalExpression(node) && node.operator !== '??');
  if ((isTest || isBoolean) && !t.isBooleanLiteral(node)) {
    out.push({ id: 'cond.to-true', replacement: () => t.booleanLiteral(true) });
    out.push({ id: 'cond.to-false', replacement: () => t.booleanLiteral(false) });
  }

  // An arrow function's expression body can give nothing back.
  if (t.isArrowFunctionExpression(parent) && path.key === 'body' && !t.isIdentifier(node, { name: 'undefined' })) {
    out.push({ id: 'arrow.to-undefined', replacement: () => t.identifier('undefined') });
  }

  out.push(...storeMutations(path));
  return out;
}

/**
 * Mutations of a string literal that is the pattern of `new RegExp("...")` or `RegExp("...")`, with no flags or a
 * string literal for them. The replacement keeps the literal's quotes.
 */
function regexPatternMutations(path) {
  const { node, parent } = path;
  if (!(t.isNewExpression(parent) || t.isCallExpression(parent)) || !t.isIdentifier(parent.callee, { name: 'RegExp' })
    || parent.arguments[0] !== node || !node.value.isWellFormed()) {
    return [];
  }

  const flags = parent.arguments[1];
  if (flags !== undefined && !t.isStringLiteral(flags)) return [];
  const quote = node.extra?.raw?.[0] === "'" ? "'" : '"';
  return mutatePattern(node.value, flags?.value ?? '', false).map((m) => ({
    id: m.id,
    replacement: () => {
      const literal = t.stringLiteral(m.pattern);
      literal.extra = { raw: quoteString(m.pattern, quote), rawValue: m.pattern };
      return literal;
    },
  }));
}

/** One optional.removal per ?. in the chain, innermost first so they come in source order. */
function optionalMutations(node) {
  return optionalLinks(node).map((link) => ({ id: 'optional.removal', replacement: (n) => withoutOptional(n, link) }));
}

/** The links of an optional chain that are optional, in source order (innermost first). */
function optionalLinks(node) {
  const links = [];
  for (let n = node, depth = 0; t.isOptionalMemberExpression(n) || t.isOptionalCallExpression(n); n = n.object ?? n.callee, depth++) {
    if (n.optional) links.unshift(depth);
  }

  return links;
}

/** A copy of the chain with the ?. of the link `depth` steps below the top made plain. */
function withoutOptional(node, depth) {
  const copy = clone(node);
  let n = copy;
  for (let i = 0; i < depth; i++) n = n.object ?? n.callee;
  n.optional = false;
  return copy;
}

const loopTypes = new Set(['WhileStatement', 'DoWhileStatement', 'ForStatement', 'ForInStatement', 'ForOfStatement']);

/**
 * True for the only statement of a body block that is itself removed by block.removal, so the two would be the same
 * mutant. The block mutant is kept, as StrykerJS reports it as a BlockStatement.
 */
function isSoleStatementOfRemovedBlock(path) {
  const block = path.parentPath;
  return !!block && t.isBlockStatement(block.node) && block.node.body.length === 1
    && !block.node.directives?.length && !!block.parent && isBodyBlock(block);
}

/**
 * Mutations for a statement: removing a call made for its side effects, an assignment or increment, a jump, or the
 * whole body of a function, if, else, loop or try.
 */
export function statementMutations(path) {
  const node = path.node;
  if (!t.isBlockStatement(node) && isSoleStatementOfRemovedBlock(path)) return [];
  if (t.isExpressionStatement(node) && (t.isCallExpression(node.expression) || t.isAwaitExpression(node.expression) && t.isCallExpression(node.expression.argument))) {
    const call = t.isAwaitExpression(node.expression) ? node.expression.argument : node.expression;
    // super() must run in a derived constructor.
    if (t.isSuper(call.callee)) return [];
    return [{ id: 'statement.call-removal', replacement: () => t.emptyStatement() }];
  }

  if (t.isExpressionStatement(node) && (t.isAssignmentExpression(node.expression) || t.isUpdateExpression(node.expression))) {
    return [{ id: 'statement.expression-removal', replacement: () => t.emptyStatement() }];
  }

  if (t.isThrowStatement(node) || t.isBreakStatement(node) || t.isContinueStatement(node) || (t.isReturnStatement(node) && !node.argument)) {
    return [{ id: 'statement.jump-removal', replacement: () => t.emptyStatement() }];
  }

  if (t.isBlockStatement(node) && node.body.length > 0 && path.parent && isBodyBlock(path)) {
    if (node.directives?.length) return [];
    return [{ id: 'block.removal', replacement: () => t.emptyStatement() }];
  }

  return [];
}

/** True for the body of a function, if, else, loop, try, catch or finally. */
function isBodyBlock(path) {
  const { parent, key } = path;
  if (t.isFunction(parent)) return key === 'body' && !setsFieldsAfterSuper(path.parentPath);
  if (t.isIfStatement(parent)) return key === 'consequent' || key === 'alternate';
  if (loopTypes.has(parent.type)) return key === 'body';
  if (t.isTryStatement(parent)) return key === 'block' || key === 'finalizer';
  return t.isCatchClause(parent) && key === 'body';
}

/**
 * True for a constructor that calls super() in a class with field initializers or parameter properties. Compilers put
 * those right after a super() at the top level of the body, and before the whole body when an `if` hides it, which
 * would break the unmutated code. StrykerJS leaves these bodies out too.
 */
function setsFieldsAfterSuper(method) {
  if (!t.isClassMethod(method.node, { kind: 'constructor' })) return false;
  const { body, params } = method.node;
  return body.body.some((s) => t.isExpressionStatement(s) && t.isCallExpression(s.expression) && t.isSuper(s.expression.callee))
    && (params.some((p) => t.isTSParameterProperty(p))
      || method.parent.body.some((m) => (t.isClassProperty(m) || t.isClassPrivateProperty(m)) && !m.static && m.value));
}
