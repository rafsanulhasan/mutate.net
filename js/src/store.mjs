// Mutators for stores: Redux, Redux Toolkit, Reselect, React's useReducer, NgRx, redux-observable and redux-saga.
// They know the libraries by what a file imports, and plain reducers by their shape: (state, action) => next state.
// rust/mutate-js-core/src/store.rs finds the same mutants.
import * as t from '@babel/types';

export const storeCatalog = [
  { id: 'store.reducer.ignore-action', description: 'a reducer returns the state it was given' },
  { id: 'store.reducer.drop-update', description: '{ ...state, a: 1, b: 2 } to { ...state, b: 2 }' },
  { id: 'store.reducer.drop-state-spread', description: '{ ...state, a: 1 } to { a: 1 }' },
  { id: 'store.reducer.mutate-state', description: '{ ...state, a: 1 } to Object.assign(state, { a: 1 }), which changes the old state' },
  { id: 'store.reducer.drop-case', description: 'remove addCase, addMatcher or addDefaultCase, or an action of an on(...)' },
  { id: 'store.reducer.drop-slice', description: 'remove a reducer from combineReducers, configureStore or provideStore' },
  { id: 'store.entity.other-operation', description: 'an entity adapter adds instead of upserting or setting, or the other way round' },
  { id: 'store.effect.ignore-action', description: 'an effect does not react to an action: ofType(a, b) to ofType(b)' },
  { id: 'store.effect.skip', description: 'a saga does not run an effect: yield put(action) to yield undefined' },
  { id: 'store.effect.reject-to-fulfill', description: 'a failed thunk succeeds: rejectWithValue(error) to error' },
  { id: 'store.dispatch.drop-unwrap', description: 'dispatch(thunk()).unwrap() to dispatch(thunk())' },
  { id: 'store.middleware.block-action', description: 'middleware does not pass an action on: next(action) to undefined' },
  { id: 'store.selector.no-memo', description: 'a createSelector that builds an object or array builds a new one on every call' },
];

const TOOLKIT = /^@reduxjs\/toolkit(\/|$)/;
const REDUX = /^(redux|@reduxjs\/toolkit(\/.*)?)$/;
const NGRX_STORE = /^@ngrx\/store$/;
const OF_TYPE = /^(@ngrx\/effects|redux-observable)$/;
const SELECTORS = /^(reselect|@reduxjs\/toolkit(\/.*)?|@ngrx\/store)$/;
const ENTITIES = /^(@reduxjs\/toolkit(\/.*)?|@ngrx\/entity)$/;
const SAGA = /^(redux-saga\/effects|typed-redux-saga(\/.*)?)$/;

const caseMethods = new Set(['addCase', 'addAsyncThunk', 'addMatcher', 'addDefaultCase']);
const entitySwaps = {
  addOne: 'upsertOne', upsertOne: 'addOne', setOne: 'addOne', addMany: 'upsertMany', upsertMany: 'addMany', setMany: 'addMany', setAll: 'setMany',
};
// Not take and delay: a saga that waits for them in a loop would never stop without them.
const sagaEffects = new Set(['put', 'putResolve', 'call', 'apply', 'cps', 'fork', 'spawn', 'cancel', 'all', 'takeEvery', 'takeLatest', 'takeLeading', 'debounce', 'throttle']);
// First parameters of functions that take an action second and are no reducers.
const notStates = new Set(['dispatch', 'next', 'store', 'api', 'context', 'ctx']);
// Methods that give a new array or object on every call.
const buildingMethods = new Set(['filter', 'map', 'flatMap', 'slice', 'concat', 'sort', 'toSorted', 'reverse', 'toReversed', 'entries', 'fromEntries', 'keys', 'values', 'assign']);

const clone = (node) => t.cloneNode(node, true, true);
const files = new WeakMap();

/** What a file imports ({ local name: [module, imported name] }) and which names hold entity adapters. */
function fileOf(path) {
  const program = path.scope.getProgramParent().path.node;
  let file = files.get(program);
  if (!file) {
    const imports = new Map();
    for (const statement of program.body) {
      if (!t.isImportDeclaration(statement)) continue;
      for (const s of statement.specifiers) {
        const imported = t.isImportSpecifier(s) ? s.imported.name ?? s.imported.value : t.isImportDefaultSpecifier(s) ? 'default' : '*';
        imports.set(s.local.name, [statement.source.value, imported]);
      }
    }

    const toolkit = [...imports.values()].some(([module]) => TOOLKIT.test(module));
    // Reducers of these libraries get a draft that may be changed.
    const drafts = toolkit || [...imports.values()].some(([module]) => module === 'immer');
    file = { imports, toolkit, drafts, adapters: new Set() };
    files.set(program, file);
    for (const statement of program.body) {
      const declaration = t.isExportNamedDeclaration(statement) ? statement.declaration : statement;
      if (!t.isVariableDeclaration(declaration)) continue;
      for (const d of declaration.declarations) {
        if (t.isIdentifier(d.id) && t.isCallExpression(d.init) && isCallOf(file, d.init, 'createEntityAdapter', ENTITIES)) file.adapters.add(d.id.name);
      }
    }
  }

  return file;
}

/** True for a call of the function `name` that the file imports from a module that matches. */
function isCallOf(file, call, name, modules) {
  if (!t.isCallExpression(call) || !t.isIdentifier(call.callee)) return false;
  const imported = file.imports.get(call.callee.name);
  return !!imported && imported[1] === name && modules.test(imported[0]);
}

/** The name of a method call: `addCase` in `builder.addCase(...)`. */
const methodName = (call) => (t.isCallExpression(call) && t.isMemberExpression(call.callee) && !call.callee.computed && t.isIdentifier(call.callee.property)
  ? call.callee.property.name : undefined);

const keyName = (property) => (!property.computed && (t.isObjectProperty(property) || t.isObjectMethod(property))
  ? property.key.name ?? property.key.value : undefined);

const isWrapper = (node) => t.isTSAsExpression(node) || t.isTSSatisfiesExpression(node);

/** The state parameter's name of a reducer; undefined for any other function. */
function reducedState(file, fn) {
  const { node, parent } = fn;
  const [first, second] = node.params ?? [];
  const parameter = t.isAssignmentPattern(first) ? first.left : first;
  if (!t.isIdentifier(parameter)) return undefined;
  const last = t.isCallExpression(parent) && parent.arguments.at(-1) === node;
  const known = (last && (isCallOf(file, parent, 'on', NGRX_STORE) || (file.toolkit && caseMethods.has(methodName(parent)))))
    || (file.toolkit && isSliceReducer(file, fn));
  if (known) return parameter.name;
  const action = t.isAssignmentPattern(second) ? second.left : second;
  const takesAction = t.isIdentifier(action, { name: 'action' })
    || (t.isObjectPattern(action) && action.properties.some((p) => t.isObjectProperty(p) && keyName(p) === 'type'));
  return node.params.length === 2 && takesAction && !notStates.has(parameter.name) ? parameter.name : undefined;
}

/** createSlice({ reducers: { name(state) { }, other: { reducer(state) { }, prepare } } }) */
function isSliceReducer(file, fn) {
  let property = t.isObjectMethod(fn.node) ? fn : fn.parentPath;
  if (!property || !(t.isObjectMethod(property.node) || t.isObjectProperty(property.node)) || !t.isObjectExpression(property.parent)) return false;
  let outer = property.parentPath.parentPath;
  if (keyName(property.node) === 'reducer' && outer && t.isObjectProperty(outer.node) && keyName(outer.node) !== 'reducers') {
    outer = outer.parentPath.parentPath;
  }

  return !!outer && t.isObjectProperty(outer.node) && keyName(outer.node) === 'reducers'
    && isCallOf(file, outer.parentPath?.parent, 'createSlice', REDUX);
}

/** True when the expression is all that `fn` returns at that point: `return x` or `() => x`. */
function isReturned(path, fn) {
  let p = path;
  while (isWrapper(p.parent)) p = p.parentPath;
  return t.isReturnStatement(p.parent) || (p.parentPath === fn && p.key === 'body');
}

/** `state`, or with `members` also `state.a.b`. */
function isStateOf(node, state, members) {
  let n = node;
  while (members && t.isMemberExpression(n)) n = n.object;
  return t.isIdentifier(n, { name: state });
}

/** condition ? changed : state, which cond.to-false and cond.to-true turn into the state. */
const hasStateBranch = (node, state) => t.isConditionalExpression(node) && (isStateOf(node.consequent, state) || isStateOf(node.alternate, state));

const without = (list, index) => list.filter((_, i) => i !== index);

/** `{ ...state, a: 1 }` and `[...state, item]` in a reducer. */
function stateCopy(node, state, returned, drafts) {
  const list = t.isObjectExpression(node) ? node.properties : t.isArrayExpression(node) ? node.elements : [];
  if (list.length < 2 || !t.isSpreadElement(list[0]) || !isStateOf(list[0].argument, state, true)) return [];
  const isObject = t.isObjectExpression(node);
  const items = isObject ? 'properties' : 'elements';
  const out = [];
  if (isObject && (list.length > 2 || !returned)) {
    for (let i = 1; i < list.length; i++) {
      if (!t.isSpreadElement(list[i])) out.push({ id: 'store.reducer.drop-update', replacement: (n) => ({ ...clone(n), properties: without(clone(n).properties, i) }) });
    }
  }

  out.push({ id: 'store.reducer.drop-state-spread', replacement: (n) => ({ ...clone(n), [items]: clone(n)[items].slice(1) }) });
  if (!drafts && isStateOf(list[0].argument, state) && list.every((e) => e !== null)) {
    out.push({
      id: 'store.reducer.mutate-state',
      replacement: isObject
        ? (n) => t.callExpression(t.memberExpression(t.identifier('Object'), t.identifier('assign')), [t.identifier(state), t.objectExpression(clone(n).properties.slice(1))])
        : (n) => t.parenthesizedExpression(t.sequenceExpression([
          t.callExpression(t.memberExpression(t.identifier(state), t.identifier('push')), clone(n).elements.slice(1)),
          t.identifier(state),
        ])),
    });
  }

  return out;
}

/** The function closest around a node. */
const functionAround = (path) => path.findParent((p) => p.isFunction());

/** store => next => action => { ... next(action) ... } */
function isMiddlewareNext(path) {
  const { node, parent } = path;
  if (!t.isIdentifier(node.callee) || node.arguments.length !== 1 || t.isExpressionStatement(parent)) return false;
  const onAction = functionAround(path);
  const onNext = onAction?.parentPath;
  const onStore = onNext?.parentPath;
  return [onAction, onNext, onStore].every((f) => t.isArrowFunctionExpression(f?.node) && f.node.params.length === 1)
    && onNext.node.body === onAction.node && onStore.node.body === onNext.node
    && onAction.node.body !== node // arrow.to-undefined
    && t.isIdentifier(onNext.node.params[0], { name: node.callee.name });
}

/** True for a function whose result is a new object or array every time: () => ({ ... }), () => xs.filter(...). */
function buildsNew(fn) {
  if (!t.isArrowFunctionExpression(fn) && !t.isFunctionExpression(fn)) return false;
  let result = fn.body;
  if (t.isBlockStatement(result)) {
    const last = result.body.at(-1);
    result = t.isReturnStatement(last) ? last.argument : undefined;
  }

  return t.isObjectExpression(result) || t.isArrayExpression(result) || buildingMethods.has(methodName(result));
}

function callMutations(file, path) {
  const { node, parent } = path;
  const args = node.arguments;
  const plain = args.every((a) => t.isExpression(a));
  const name = methodName(node);
  if (file.toolkit && caseMethods.has(name) && !(t.isExpressionStatement(parent) && !t.isCallExpression(node.callee.object))) {
    return [{ id: 'store.reducer.drop-case', replacement: (n) => clone(n.callee.object) }];
  }

  const dropArgument = (id) => (_, i) => ({ id, replacement: (n) => ({ ...clone(n), arguments: without(clone(n).arguments, i) }) });
  if (plain && isCallOf(file, node, 'on', NGRX_STORE)) return args.slice(0, -1).map(dropArgument('store.reducer.drop-case'));
  if (plain && isCallOf(file, node, 'ofType', OF_TYPE)) return args.map(dropArgument('store.effect.ignore-action'));
  if (file.toolkit && args.length <= 2 && plain && (name === 'rejectWithValue' || t.isIdentifier(node.callee, { name: 'rejectWithValue' }))) {
    return [{ id: 'store.effect.reject-to-fulfill', replacement: (n) => (n.arguments.length ? clone(n.arguments[0]) : t.identifier('undefined')) }];
  }

  if (name === 'unwrap' && args.length === 0 && t.isCallExpression(node.callee.object)
    && (file.toolkit || t.isIdentifier(node.callee.object.callee, { name: 'dispatch' }))) {
    return [{ id: 'store.dispatch.drop-unwrap', replacement: (n) => clone(n.callee.object) }];
  }

  if (t.isYieldExpression(parent) && !parent.delegate && t.isIdentifier(node.callee)) {
    const [module, imported] = file.imports.get(node.callee.name) ?? [];
    if (module && SAGA.test(module) && sagaEffects.has(imported)) return [{ id: 'store.effect.skip', replacement: () => t.identifier('undefined') }];
  }

  if (isMiddlewareNext(path)) return [{ id: 'store.middleware.block-action', replacement: () => t.identifier('undefined') }];
  if (t.isMemberExpression(node.callee) && isAdapterOperation(file, node.callee)) {
    return [{
      id: 'store.entity.other-operation',
      replacement: (n) => {
        const c = clone(n);
        c.callee.property = t.identifier(entitySwaps[name]);
        return c;
      },
    }];
  }

  if (plain && args.length > 1 && isCallOf(file, node, 'createSelector', SELECTORS) && buildsNew(args.at(-1))) {
    return [{ id: 'store.selector.no-memo', text: 'createSelector(...) without memoization', replacement: (n) => withoutMemo(clone(n)) }];
  }

  return [];
}

const isAdapterOperation = (file, member) => !member.computed && t.isIdentifier(member.object) && file.adapters.has(member.object.name)
  && t.isIdentifier(member.property) && Object.hasOwn(entitySwaps, member.property.name);

/** The selector with everything it has (resultFunc, projector, ...), but called it computes its result every time. */
function withoutMemo(call) {
  const id = (name) => t.identifier(name);
  const get = (name, index) => t.callExpression(t.memberExpression(id(name), id('at')), [index]);
  const inputs = t.callExpression(t.memberExpression(id('f'), id('slice')), [t.numericLiteral(0), t.unaryExpression('-', t.numericLiteral(1))]);
  const values = t.callExpression(t.memberExpression(inputs, id('map')), [t.arrowFunctionExpression([id('g')], t.callExpression(id('g'), [t.spreadElement(id('a'))]))]);
  const compute = t.arrowFunctionExpression([t.restElement(id('a'))], t.callExpression(get('f', t.unaryExpression('-', t.numericLiteral(1))), [t.spreadElement(values)]));
  const selector = t.callExpression(call.callee, [t.spreadElement(id('f'))]);
  const make = t.arrowFunctionExpression([t.restElement(id('f'))], t.callExpression(t.memberExpression(id('Object'), id('assign')), [compute, selector]));
  return t.callExpression(t.parenthesizedExpression(make), call.arguments);
}

/** The object of combineReducers({ ... }), provideStore({ ... }), StoreModule.forRoot({ ... }) or configureStore({ reducer: { ... } }). */
function isReducerMap(file, path) {
  const { node, parent } = path;
  if (t.isCallExpression(parent) && parent.arguments[0] === node) {
    return isCallOf(file, parent, 'combineReducers', /^(redux|@reduxjs\/toolkit(\/.*)?|@ngrx\/store)$/) || isCallOf(file, parent, 'provideStore', NGRX_STORE)
      || (methodName(parent) === 'forRoot' && t.isIdentifier(parent.callee.object) && file.imports.get(parent.callee.object.name)?.[1] === 'StoreModule');
  }

  return t.isObjectProperty(parent) && parent.value === node && keyName(parent) === 'reducer'
    && isCallOf(file, path.parentPath.parentPath?.parent, 'configureStore', REDUX);
}

/**
 * True in the function that Redux Toolkit builds a reducer with: createReducer(state, (builder) => ...), or extraReducers
 * and reducers of createSlice. It runs one time, at the first use of the reducer, so whichever test is first reaches it
 * and every test depends on it.
 */
export function runsOnce(path) {
  const file = fileOf(path);
  const fn = file.toolkit ? functionAround(path) : undefined;
  if (!fn) return false;
  if (t.isCallExpression(fn.parent)) return fn.key === 1 && isCallOf(file, fn.parent, 'createReducer', REDUX);
  const property = t.isObjectMethod(fn.node) ? fn : fn.parentPath;
  return (t.isObjectMethod(property.node) || (t.isObjectProperty(property.node) && property.node.value === fn.node))
    && ['extraReducers', 'reducers'].includes(keyName(property.node)) && isCallOf(file, property.parentPath?.parent, 'createSlice', REDUX);
}

/** The store mutations of an expression node. */
export function storeMutations(path) {
  const { node } = path;
  if (isWrapper(node)) return [];
  const file = fileOf(path);
  const out = [];
  const fn = functionAround(path);
  const state = fn ? reducedState(file, fn) : undefined;
  if (state !== undefined) {
    const returned = isReturned(path, fn);
    if (returned && !isStateOf(node, state) && !hasStateBranch(node, state)) {
      out.push({ id: 'store.reducer.ignore-action', replacement: () => t.identifier(state) });
    }

    out.push(...stateCopy(node, state, returned, file.drafts));
  }

  if (t.isCallExpression(node)) out.push(...callMutations(file, path));
  else if (t.isMemberExpression(node) && isAdapterOperation(file, node)) {
    const to = entitySwaps[node.property.name];
    out.push({ id: 'store.entity.other-operation', replacement: (n) => ({ ...clone(n), property: t.identifier(to) }) });
  } else if (t.isObjectExpression(node) && node.properties.length > 1 && isReducerMap(file, path)) {
    node.properties.forEach((p, i) => {
      if (!t.isSpreadElement(p)) out.push({ id: 'store.reducer.drop-slice', replacement: (n) => ({ ...clone(n), properties: without(clone(n).properties, i) }) });
    });
  }

  return out;
}
