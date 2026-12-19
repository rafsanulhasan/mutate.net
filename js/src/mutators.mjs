// Mutators for JavaScript and TypeScript. Each one looks at a Babel node and returns the mutated
// replacements: { id, description, replacement(node) }. A replacement builds a new node from a clone of the
// original, so it can be applied both to the untouched node (for the report text) and to the instrumented
// node (whose children already hold their own schemata).
import * as t from '@babel/types';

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
  { id: 'array.to-empty', description: '[a, b] to []' },
  { id: 'method.swap', description: 'some/every, startsWith/endsWith, min/max, ... swapped' },
  { id: 'method.filter-removal', description: 'xs.filter(f) to xs' },
  { id: 'statement.call-removal', description: 'remove a call statement' },
];

/**
 * Mutations for an expression node. `path` gives the context (parent, key) so mutators can skip places where a
 * change would not compile or would change only a type.
 */
export function expressionMutations(path) {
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
      break;
    case 'TemplateLiteral':
      if (node.quasis.some((q) => q.value.raw.length > 0) || node.expressions.length > 0) {
        out.push({ id: 'string.template-to-empty', replacement: () => t.templateLiteral([t.templateElement({ raw: '', cooked: '' }, true)], []) });
      }
      break;
    case 'ArrayExpression':
      if (node.elements.length > 0) out.push({ id: 'array.to-empty', replacement: () => t.arrayExpression([]) });
      break;
    case 'CallExpression':
    case 'OptionalCallExpression': {
      const callee = node.callee;
      const isMember = t.isMemberExpression(callee) || t.isOptionalMemberExpression(callee);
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
        if (name === 'filter' && node.type === 'CallExpression' && !t.isSuper(callee.object)) {
          out.push({ id: 'method.filter-removal', replacement: (n) => clone(n.callee.object) });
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
  if (isTest && !t.isBooleanLiteral(node)) {
    out.push({ id: 'cond.to-true', replacement: () => t.booleanLiteral(true) });
    out.push({ id: 'cond.to-false', replacement: () => t.booleanLiteral(false) });
  }

  return out;
}

/** Mutations for a statement: removing a call made for its side effects. */
export function statementMutations(path) {
  const node = path.node;
  if (t.isExpressionStatement(node) && (t.isCallExpression(node.expression) || t.isAwaitExpression(node.expression) && t.isCallExpression(node.expression.argument))) {
    const call = t.isAwaitExpression(node.expression) ? node.expression.argument : node.expression;
    // super() must run in a derived constructor.
    if (t.isSuper(call.callee)) return [];
    return [{ id: 'statement.call-removal', replacement: () => t.emptyStatement() }];
  }

  return [];
}
