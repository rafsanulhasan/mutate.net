// Mutators for RxJS: operators that combine, select or time values differently, operators that are left out, and errors
// nobody looks after. The ids name what an operator does, so they are the same for the reactive libraries of the other
// languages. rust/mutate-js-core/src/rxjs.rs holds the same tables and rules.
import * as t from '@babel/types';

/** Operators and what takes their place: [id, description, { from: to }]. */
const swaps = [
  ['rx.combine-latest-to-zip', 'combineLatest([a, b]) to zip([a, b])', { combineLatest: 'zip', combineLatestWith: 'zipWith' }],
  ['rx.zip-to-combine-latest', 'zip([a, b]) to combineLatest([a, b])', { zip: 'combineLatest', zipWith: 'combineLatestWith' }],
  ['rx.merge-to-concat', 'merge(a, b) to concat(a, b), mergeMap(f) to concatMap(f)', { merge: 'concat', mergeWith: 'concatWith', mergeMap: 'concatMap', mergeAll: 'concatAll' }],
  ['rx.concat-to-merge', 'concat(a, b) to merge(a, b), concatMap(f) to mergeMap(f)', { concat: 'merge', concatWith: 'mergeWith', concatMap: 'mergeMap', concatAll: 'mergeAll' }],
  ['rx.switch-to-merge', 'switchMap(f) to mergeMap(f): keep the older inner streams too', { switchMap: 'mergeMap', switchAll: 'mergeAll' }],
  ['rx.merge-to-switch', 'mergeMap(f) to switchMap(f): drop the older inner streams', { mergeMap: 'switchMap', mergeAll: 'switchAll' }],
  ['rx.exhaust-to-merge', 'exhaustMap(f) to mergeMap(f): do not skip values while an inner stream runs', { exhaustMap: 'mergeMap', exhaustAll: 'mergeAll' }],
  ['rx.race-to-merge', 'race(a, b) to merge(a, b)', { race: 'merge', raceWith: 'mergeWith' }],
  ['rx.take-to-skip', 'take(n) to skip(n)', { take: 'skip' }],
  ['rx.skip-to-take', 'skip(n) to take(n)', { skip: 'take' }],
  ['rx.take-while-to-skip-while', 'takeWhile(p) to skipWhile(p)', { takeWhile: 'skipWhile' }],
  ['rx.skip-while-to-take-while', 'skipWhile(p) to takeWhile(p)', { skipWhile: 'takeWhile' }],
  ['rx.take-until-to-skip-until', 'takeUntil(other) to skipUntil(other)', { takeUntil: 'skipUntil' }],
  ['rx.skip-until-to-take-until', 'skipUntil(other) to takeUntil(other)', { skipUntil: 'takeUntil' }],
  ['rx.take-last-to-skip-last', 'takeLast(n) to skipLast(n)', { takeLast: 'skipLast' }],
  ['rx.skip-last-to-take-last', 'skipLast(n) to takeLast(n)', { skipLast: 'takeLast' }],
  ['rx.debounce-to-throttle', 'debounceTime(t) to throttleTime(t): send while values keep coming', { debounceTime: 'throttleTime', debounce: 'throttle' }],
  ['rx.throttle-to-debounce', 'throttleTime(t) and auditTime(t) to debounceTime(t): send only after a pause', { throttleTime: 'debounceTime', throttle: 'debounce', auditTime: 'debounceTime', audit: 'debounce' }],
  ['rx.first-to-last', 'first() to last()', { first: 'last' }],
  ['rx.last-to-first', 'last() to first()', { last: 'first' }],
  ['rx.min-to-max', 'min() to max()', { min: 'max' }],
  ['rx.max-to-min', 'max() to min()', { max: 'min' }],
  ['rx.scan-to-reduce', 'scan(f) to reduce(f): only the last result', { scan: 'reduce' }],
  ['rx.reduce-to-scan', 'reduce(f) to scan(f): every result on the way', { reduce: 'scan' }],
  ['rx.replay-to-publish', 'shareReplay() to share(): late subscribers miss the earlier values', { shareReplay: 'share' }],
];

/** Operators that keep the type of the stream, so the stream can do without them. */
const removals = [
  ['rx.remove-filter', 'remove filter(p)', ['filter']],
  ['rx.remove-distinct', 'remove distinct() and distinctUntilChanged()', ['distinct', 'distinctUntilChanged', 'distinctUntilKeyChanged']],
  ['rx.remove-debounce', 'remove debounceTime(t)', ['debounceTime', 'debounce']],
  ['rx.remove-throttle', 'remove throttleTime(t), auditTime(t) and sampleTime(t)', ['throttleTime', 'throttle', 'auditTime', 'audit', 'sampleTime', 'sample']],
  ['rx.remove-delay', 'remove delay(t)', ['delay', 'delayWhen']],
  ['rx.remove-start-with', 'remove startWith(x)', ['startWith']],
  ['rx.remove-append', 'remove endWith(x)', ['endWith']],
  ['rx.remove-default-if-empty', 'remove defaultIfEmpty(x)', ['defaultIfEmpty']],
  ['rx.remove-catch', 'remove catchError(f)', ['catchError', 'onErrorResumeNextWith']],
  ['rx.remove-retry', 'remove retry(n)', ['retry', 'retryWhen']],
  ['rx.remove-repeat', 'remove repeat(n)', ['repeat', 'repeatWhen']],
  ['rx.remove-timeout', 'remove timeout(t)', ['timeout']],
  ['rx.remove-tap', 'remove tap(f)', ['tap']],
  ['rx.remove-finally', 'remove finalize(f)', ['finalize']],
  ['rx.remove-take', 'remove take(n)', ['take']],
  ['rx.remove-take-until', 'remove takeUntil(other) and takeUntilDestroyed()', ['takeUntil', 'takeUntilDestroyed']],
  ['rx.remove-share', 'remove share() and shareReplay(): every subscriber starts the source again', ['share', 'shareReplay']],
];

const handlers = [
  ['rx.drop-error-handler', 'subscribe({ next, error }) to subscribe({ next })'],
  ['rx.drop-completed-handler', 'subscribe({ next, complete }) to subscribe({ next })'],
  ['rx.error-to-completed', 'subject.error(e) to subject.complete()'],
];

export const rxjsCatalog = [...swaps, ...removals, ...handlers].map(([id, description]) => ({ id, description }));

const swapsOf = new Map();
for (const [id, , names] of swaps) {
  for (const [from, to] of Object.entries(names)) swapsOf.set(from, [...(swapsOf.get(from) ?? []), { id, to }]);
}

const removalOf = new Map(removals.flatMap(([id, , names]) => names.map((name) => [name, id])));

/** The modules operators come from, and the name a mutated file gets the whole module under. */
const modules = new Map([
  ['rxjs', '__mutateRx$'],
  ['rxjs/operators', '__mutateRxOperators$'],
  ['@angular/core/rxjs-interop', undefined],
]);

const clone = (node) => t.cloneNode(node, true, true);

/**
 * What a file calls RxJS by: the local names of the operators it imports or requires, the names of whole modules, and
 * whether the file uses RxJS at all. Null when it does not.
 */
export function rxjsNames(program) {
  const names = { operators: new Map(), namespaces: new Set(), styles: new Map() };
  const add = (source, style, local, imported) => {
    if (imported === undefined) names.namespaces.add(local);
    else names.operators.set(local, { name: imported, source });
    if (!names.styles.has(source)) names.styles.set(source, style);
  };
  for (const statement of program.body) {
    if (t.isImportDeclaration(statement) && modules.has(statement.source.value) && statement.importKind !== 'type') {
      for (const s of statement.specifiers) {
        if (t.isImportSpecifier(s) && s.importKind !== 'type') add(statement.source.value, 'import', s.local.name, s.imported.name ?? s.imported.value);
        else if (t.isImportNamespaceSpecifier(s)) add(statement.source.value, 'import', s.local.name);
      }
    } else if (t.isVariableDeclaration(statement)) {
      for (const { id, init } of statement.declarations) {
        if (!t.isCallExpression(init) || !t.isIdentifier(init.callee, { name: 'require' })) continue;
        const source = init.arguments.length === 1 && t.isStringLiteral(init.arguments[0]) ? init.arguments[0].value : undefined;
        if (!modules.has(source)) continue;
        if (t.isIdentifier(id)) add(source, 'require', id.name);
        for (const p of t.isObjectPattern(id) ? id.properties : []) {
          if (t.isObjectProperty(p) && !p.computed && t.isIdentifier(p.key) && t.isIdentifier(p.value)) add(source, 'require', p.value.name, p.key.name);
        }
      }
    }
  }

  return names.styles.size > 0 ? names : null;
}

/** The statements that give the mutants of `code` the modules they take other operators from. */
export function rxjsPrelude(names, code) {
  if (!names) return '';
  return [...names.styles].map(([source, style]) => {
    const name = modules.get(source);
    if (!name || !code.includes(name + '.')) return '';
    return style === 'import' ? `import * as ${name} from '${source}';` : `var ${name} = require('${source}');`;
  }).join('');
}

/** True for a call on the whole module (`Rx.filter(...)`), which is no array method. */
export const isRxjsNamespace = (names, node) => !!names && t.isIdentifier(node) && names.namespaces.has(node.name);

/** The operator a call names: { name, call(n, to) }, where `call` makes a copy that calls another one. */
function operatorOf(names, callee) {
  if (t.isIdentifier(callee) && names.operators.has(callee.name)) {
    const { name, source } = names.operators.get(callee.name);
    return { name, to: (c, other) => { c.callee = t.memberExpression(t.identifier(modules.get(source)), t.identifier(other)); } };
  }

  if (t.isMemberExpression(callee) && !callee.computed && isRxjsNamespace(names, callee.object)) {
    return { name: callee.property.name, to: (c, other) => { c.callee.property = t.identifier(other); } };
  }

  return undefined;
}

/** Mutations of a call: an operator, `subscribe` with handlers in a row, or `subject.error(e)`. */
export function rxjsCallMutations(names, node) {
  const out = [];
  if (!names || node.type !== 'CallExpression') return out;
  const operator = operatorOf(names, node.callee);
  if (operator) {
    for (const { id, to } of swapsOf.get(operator.name) ?? []) {
      if (!fits(operator.name, node.arguments)) continue;
      out.push({
        id,
        replacement: (n) => {
          const c = clone(n);
          operator.to(c, to);
          if (operator.name === 'shareReplay') c.arguments = [];
          return c;
        },
      });
    }

    const removal = removalOf.get(operator.name);
    if (removal) out.push({ id: removal, replacement: () => t.arrowFunctionExpression([t.identifier('source')], t.identifier('source')) });
    return out;
  }

  const { callee } = node;
  if (!t.isMemberExpression(callee) || callee.computed) return out;
  if (callee.property.name === 'subscribe' && !node.arguments.some((a) => t.isSpreadElement(a))) {
    const last = node.arguments.length - 1;
    if (last >= 1 && last <= 2) {
      const withoutError = (c) => { if (last === 1) c.arguments.pop(); else c.arguments[1] = t.identifier('undefined'); };
      out.push({ id: 'rx.drop-error-handler', replacement: (n) => edited(n, withoutError) });
    }

    if (last === 2) out.push({ id: 'rx.drop-completed-handler', replacement: (n) => edited(n, (c) => { c.arguments.pop(); }) });
  }

  if (callee.property.name === 'error' && node.arguments.length === 1 && isObserverName(callee.object)) {
    out.push({
      id: 'rx.error-to-completed',
      replacement: (n) => edited(n, (c) => {
        c.callee.property = t.identifier('complete');
        c.arguments = [];
      }),
    });
  }

  return out;
}

/** Mutations of the observer in `stream.subscribe({ next, error, complete })`: one handler less. */
export function observerMutations(node, parent) {
  if (!t.isCallExpression(parent) || parent.arguments[0] !== node || !t.isMemberExpression(parent.callee) || parent.callee.computed
    || parent.callee.property.name !== 'subscribe' || node.properties.length < 2) {
    return [];
  }

  return node.properties.flatMap((p, i) => {
    const name = !t.isSpreadElement(p) && !p.computed && t.isIdentifier(p.key) ? p.key.name : undefined;
    const id = name === 'error' ? 'rx.drop-error-handler' : name === 'complete' ? 'rx.drop-completed-handler' : undefined;
    return id ? [{ id, replacement: (n) => edited(n, (c) => { c.properties.splice(i, 1); }) }] : [];
  });
}

function edited(node, edit) {
  const c = clone(node);
  edit(c);
  return c;
}

/** False for a call the other operator cannot take: combineLatest of an object, or takeWhile that keeps the last value. */
function fits(name, args) {
  if (name === 'combineLatest') return !t.isObjectExpression(args[0]);
  return name !== 'takeWhile' || args.length < 2;
}

/** subscriber, observer, somethingSubject and something$: console.error(e) and log.error(e) are something else. */
function isObserverName(node) {
  const name = t.isIdentifier(node) ? node.name
    : t.isMemberExpression(node) && !node.computed ? (t.isPrivateName(node.property) ? node.property.id.name : node.property.name)
      : '';
  return /^(?:subscriber|observer)$|subject$|\$$/i.test(name);
}
