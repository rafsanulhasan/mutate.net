// Tests for the RxJS mutators (src/rxjs.mjs, and rust/mutate-js-core/src/rxjs.rs for the Rust engine).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { existsSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { analyze, place } from '../src/instrument.mjs';
import { rxjsCatalog } from '../src/rxjs.mjs';
import { checkOnNode, mutateFixture } from './rxjs-engines.mjs';

const here = path.dirname(fileURLToPath(import.meta.url));
const core = path.resolve(here, '../../rust/mutate-js-core/target/release', process.platform === 'win32' ? 'mutate-js-core.exe' : 'mutate-js-core');
const noCore = !existsSync(core) && 'cargo build --release in rust/mutate-js-core first';

/** The rx.* mutants of `code`, as "id: text". */
const rx = (code) => analyze(code, 'x.ts').mutations.filter((m) => m.id.startsWith('rx.')).map((m) => `${m.id}: ${m.replacementText}`);

for (const engine of ['babel', core]) {
  test(`every RxJS mutant changes what its stream does (${engine === core ? 'Rust' : 'Babel'} engine)`, { skip: engine === core && noCore }, async () => {
    const mutated = mutateFixture(engine);
    assert.deepEqual(new Set(mutated.mutants.map((m) => m.mutatorId)), new Set(rxjsCatalog.map((m) => m.id)));
    const { original, changed } = await checkOnNode(mutated);
    assert.equal(original.combineLatest, '1 ["a","d"], 2 ["b","d"], 4 ["c","d"], 5 ["c","e"], 6 end');
    assert.deepEqual(Object.values(original).filter((line) => line.startsWith('threw')), []);
    const survivors = mutated.mutants.filter((m) => Object.keys(changed[m.id]).length === 0);
    assert.deepEqual(survivors.map((m) => `${m.mutatorId} at line ${m.location.startLine}`), []);
  });
}

test('the Rust engine finds the same RxJS mutants with the same text', { skip: noCore }, () => {
  // Babel prints a mutant again, so its spaces, parentheses and quotes can differ, and with them the key.
  const plain = (text) => text.replace(/[\s();,]/g, '').replaceAll('"', "'");
  const strip = ({ mutants }) => mutants.map((m) => [m.id, m.mutatorId, m.location, plain(m.originalText), plain(m.replacementText)]);
  assert.deepEqual(strip(mutateFixture(core)), strip(mutateFixture('babel')));
});

test('swaps an operator for the one of the same module', () => {
  assert.deepEqual(rx("import { switchMap } from 'rxjs';\nx.pipe(switchMap(load));"), ['rx.switch-to-merge: __mutateRx$.mergeMap(load)']);
  assert.deepEqual(rx("import * as Rx from 'rxjs';\nx.pipe(Rx.switchMap(load));"), ['rx.switch-to-merge: Rx.mergeMap(load)']);
  assert.deepEqual(rx("const { max: most } = require('rxjs/operators');\nx.pipe(most());"), ['rx.max-to-min: __mutateRxOperators$.min()']);
});

test('a file gets a module only for the mutants that use it', () => {
  const code = (source) => {
    const analysis = analyze(source, 'x.js');
    return place(analysis, (m) => analysis.mutations.indexOf(m) + 1);
  };
  assert.match(code("import { max } from 'rxjs';\nx.pipe(max());"), /import \* as __mutateRx\$ from ['"]rxjs['"];/);
  assert.match(code("const { max } = require('rxjs');\nx.pipe(max());"), /var __mutateRx\$ = require\(['"]rxjs['"]\);/);
  assert.doesNotMatch(code("import { tap } from 'rxjs';\nx.pipe(tap(log));"), /import \* as/);
});

test('leaves out an operator of Angular', () => {
  assert.deepEqual(rx("import { takeUntilDestroyed } from '@angular/core/rxjs-interop';\nx.pipe(takeUntilDestroyed());"), ['rx.remove-take-until: source => source']);
});

test('leaves code without RxJS alone', () => {
  assert.deepEqual(rx("import { filter } from 'lodash';\nfilter(a, b); subject.error(e); a.subscribe(b, c);"), []);
  assert.deepEqual(rx("import type { Observable } from 'rxjs';\nsubject.error(e);"), []);
  assert.deepEqual(rx("import { Subject } from 'rxjs';\nconsole.error(e); this.log.error(e);"), []);
  assert.deepEqual(rx("import { Subject } from 'rxjs';\nclass A { #total$; f() { this.#total$.error(e); } }"), ['rx.error-to-completed: this.#total$.complete()']);
});

test('does not mistake an operator for an array method', () => {
  const ids = analyze("import * as Rx from 'rxjs';\nx.pipe(Rx.filter(f), Rx.find(g));", 'x.js').mutations.map((m) => m.id);
  assert.deepEqual(ids.filter((id) => id.startsWith('method.')), []);
});
