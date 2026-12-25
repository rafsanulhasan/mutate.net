# mutate-js-core

The JavaScript/TypeScript mutation engine of mutate.net, in Rust on [oxc](https://oxc.rs). It finds and numbers
mutants and writes the instrumented code; the Node drivers in `js/` run the tests.
See [docs/milestones/m6.md](../../docs/milestones/m6.md).

```powershell
cargo build --release
cargo test
```

| File | What it does |
| --- | --- |
| `src/mutators.rs` | The mutator catalog: the same ids and descriptions as `js/src/mutators.mjs` |
| `src/regex.rs` | The `regex.*` pattern mutations: the same algorithm as `js/src/regex.mjs` |
| `src/store.rs` | The `store.*` mutations for Redux, NgRx and other stores: the same algorithm as `js/src/store.mjs` |
| `src/rxjs.rs` | The `rx.*` mutations for RxJS: the same tables and rules as `js/src/rxjs.mjs` |
| `src/analyze.rs` | Parses a file and finds its mutants, with the Babel engine's placement rules |
| `src/place.rs` | Places every mutant in the source as text (mutant schemata) |
| `src/project.rs` | Finds the files, numbers the mutants across them, builds the JSON |
| `src/stats.rs` | Time and allocations per phase on stderr, when `MUTATE_STATS` is set |
| `src/main.rs` | The `instrument`, `place` and `list-mutators` commands |

The Node drivers use it when `MUTATE_JS_CORE` points at the binary. mutate.net sets that to the engine it ships, so this
engine is the default, and Babel is the fallback.
