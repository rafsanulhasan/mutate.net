# Mutators by language

Every mutator mutate.net has, by language. The [Common Mutators](#common-mutators) are in every source
language but assembly; each language's own section lists what it has on top. A change has the same id in C# and F# (but for `number.*` and `collection.*` in F#), and mostly in the other languages.

| Language | Mutators | Common | Own section |
| --- | --- | --- | --- |
| C# | 449 | 22 | [C#](#c), and [IL mutators](#il-mutators) with `--il` |
| F# | 284 | 22 | [F#](#f) |
| JavaScript and TypeScript | 130 | 22 | [JavaScript and TypeScript](#javascript-and-typescript) |
| Rust | 72 | 22 | [Rust](#rust) |
| Go | 78 | 22 | [Go](#go) |
| Python | 123 | 22 | [Python](#python) |
| Java | 127 | 22 | [Java](#java), and [bytecode mutators](#java-bytecode-mutators) with `--bytecode` |
| C and C++ | 51 | 22 | [C and C++](#c-and-c) |
| PHP | 148 | 22 | [PHP](#php) |
| Assembly | 26 | - | [Assembly](#assembly) |
| WebAssembly | 26 | - | [WebAssembly](#webassembly), with `--wasm` |
| Machine code | 26 | - | [Machine code](#machine-code), with `--native` |
| LLVM IR | 26 | - | [LLVM IR](#llvm-ir), with `--llvm` |

- `dotnet mutate list-mutators --language <csharp|fsharp|javascript|rust|go|python|java|cpp|assembly|php|wasm|native|llvm>` prints the same lists.
- `--exclude-mutator <id or group.*>` turns mutators off, in every language.
- C#'s 449 are 342 for any project, 37 for compiled code (`il.*`), and five sets that wait for what they are made for:
  17 for Blazor components (`blazor.*`, [blazor.md](blazor.md)), 14 for Razor Pages and MVC views (`razorpages.*`,
  [razor-pages.md](razor-pages.md)), 17 for FsCheck and CsCheck tests (`property.*`,
  [property-testing.md](property-testing.md)), 13 for architecture tests (`arch.*`,
  [architecture-tests.md](architecture-tests.md)) and 9 for Playwright tests (`playwright.page.*` and `playwright.server.*`,
  [playwright.md](playwright.md)).
- `store.*` are for Redux, Fluxor and other stores: [stores.md](stores.md).
- `rx.*` and `reactiveui.*` are for Rx.NET, RxJS, ReactiveUI and other libraries of streams: [reactive.md](reactive.md).
- **Profile** and **Level** say when a C# or F# mutator runs: `default` ones always, `strong` and `all` ones with
  `--mutator-profile` or `--include-mutator`; levels are for `--mutation-level`. See
  [mutator-profiles.md](mutator-profiles.md). The other languages run all of theirs.
- A row with two ids is a swap, one id for each direction.

## Common Mutators

Common to C#, F#, JavaScript and TypeScript, Rust, Go, Python, Java, C, C++ and PHP.

<!-- mutators:common -->
| Kind | Change | Id |
| --- | --- | --- |
| Arithmetic | `+` → `-` | `arith.plus-to-minus` |
|  | `-` → `+` | `arith.minus-to-plus` |
|  | `*` → `/` | `arith.mul-to-div` |
|  | `/` → `*` | `arith.div-to-mul` |
|  | `%` → `*`, or `/` in Rust and Python | `arith.mod-to-mul` (C#, F#, JS/TS, Go, Java, C and C++, PHP); `arith.mod-to-div` (Rust, Python) |
| Relational | `<` → `<=` | `rel.lt-to-le` |
|  | `<=` → `<` | `rel.le-to-lt` |
|  | `<=` → `>` | `rel.le-to-gt` |
|  | `>` → `>=` | `rel.gt-to-ge` |
|  | `>=` → `>` | `rel.ge-to-gt` |
|  | `>=` → `<` | `rel.ge-to-lt` |
| Equality | `==` → `!=` (`=` → `<>` in F#) | `eq.eq-to-ne` |
|  | `!=` → `==` (`<>` → `=` in F#) | `eq.ne-to-eq` |
| Logical | `&&` → `\|\|` (`and` → `or` in Python) | `logic.and-to-or` |
|  | `\|\|` → `&&` (`or` → `and` in Python) | `logic.or-to-and` |
|  | `!x` → `x` (`not x` in F# and Python) | `logic.remove-not` (C#, F#); `unary.not-removal` (JS/TS, Rust, Go, Python, Java, C and C++, PHP) |
| Bitwise | `&` → `\|` (`&&&` → `\|\|\|` in F#) | `bit.and-to-or` |
|  | `\|` → `&` (`\|\|\|` → `&&&` in F#) | `bit.or-to-and` |
|  | `^` → `&` (`^^^` → `&&&` in F#) | `bit.xor-to-and` |
|  | `<<` → `>>` (`<<<` → `>>>` in F#) | `bit.shl-to-shr` |
|  | `>>` → `<<` (`>>>` → `<<<` in F#) | `bit.shr-to-shl` |
| Unary | `-x` → `x` (`+x` in Python) | `unary.remove-negate` (C#, F#); `unary.negate-removal` (JS/TS, Rust, Go, Java, C and C++, PHP); `unary.minus-to-plus` (Python) |
<!-- /mutators -->

Nearly common: `true` ↔ `false` (`bool.true-to-false`, `bool.false-to-true`) is in every language but Go. Compound
assignments (`assign.*`, `+=` → `-=`) are in every language but F#, which has none.

## C#

The [Common Mutators](#common-mutators), and these.

<!-- mutators:csharp -->
| Kind | Id | Change | Profile | Level |
| --- | --- | --- | --- | --- |
| `arch` | `arch.dependent-dependency` | a type uses a project that depends on its own project | strong | Advanced |
|  | `arch.drop-interface-prefix` | IContractRepository → ContractRepository | strong | Advanced |
|  | `arch.drop-suffix` | AccountService → Account, for a suffix that several types share | default | Standard |
|  | `arch.make-mutable` | a readonly field of an immutable type → not readonly | strong | Advanced |
|  | `arch.make-public` | internal type → public type | default | Standard |
|  | `arch.move-namespace` | a type with a shared suffix moves to the parent namespace | default | Standard |
|  | `arch.package-dependency` | a type uses a package that only other projects of the solution use | strong | Advanced |
|  | `arch.peer-dependency` | namespaces A and B both use C, but not each other → A uses B (two features or two adapters get tied) | strong | Advanced |
|  | `arch.remove-attribute` | an attribute that several types carry is removed from one | strong | Advanced |
|  | `arch.reverse-dependency` | namespace B uses A → A also uses B (a layer depends on the one above it) | default | Standard |
|  | `arch.sibling-dependency` | a type uses a project of the solution that is unrelated to its own project | default | Standard |
|  | `arch.skip-layer` | namespace A uses B and B uses C → A also uses C (a layer is skipped) | strong | Advanced |
|  | `arch.unseal` | sealed class → class | default | Standard |
| `argument` | `argument.remove-optional` | drop an argument to an optional parameter: M(a, b) → M(a) | strong | Advanced |
| `assign` | `assign.add-to-sub`, `assign.sub-to-add` | += ↔ -= | default | Standard |
|  | `assign.and-to-or`, `assign.or-to-and` | &= ↔ \|= | default | Standard |
|  | `assign.and-to-xor`, `assign.xor-to-and` | &= ↔ ^= | default | Standard |
|  | `assign.coalesce-to-plain` | ??= → = | default | Standard |
|  | `assign.div-to-mul`, `assign.mul-to-div` | /= ↔ \*= | default | Standard |
|  | `assign.mod-to-mul` | %= → \*= | default | Standard |
|  | `assign.or-to-xor`, `assign.xor-to-or` | \|= ↔ ^= | default | Standard |
|  | `assign.shl-to-shr`, `assign.shr-to-shl` | \<\<= ↔ \>\>= | default | Standard |
|  | `assign.shl-to-ushr`, `assign.ushr-to-shl` | \<\<= ↔ \>\>\>= | default | Standard |
|  | `assign.shr-to-ushr`, `assign.ushr-to-shr` | \>\>= ↔ \>\>\>= | default | Standard |
| `async` | `async.configure-await-capture` | ConfigureAwait(false) → resume on the caller's context (always, when a context is captured) | default | Standard |
|  | `async.configure-await-release` | ConfigureAwait(true) → resume off the caller's context (always on the thread pool when a context is captured) | default | Standard |
|  | `async.whenall-to-whenany`, `async.whenany-to-whenall` | Task.WhenAll() ↔ Task.WhenAny() | default | Standard |
| `bit` | `bit.shl-to-ushr`, `bit.ushr-to-shl` | \<\< ↔ \>\>\> | default | Basic |
|  | `bit.shr-to-ushr`, `bit.ushr-to-shr` | \>\> ↔ \>\>\> | default | Basic |
|  | `bit.xor-to-not` | a ^ b → \~(a ^ b) | default | Basic |
| `blazor` | `blazor.bind-one-way` | @bind keeps showing the value but no longer writes it back | default | Standard |
|  | `blazor.remove-attribute` | remove an attribute whose value is C#, or @attributes | default | Standard |
|  | `blazor.remove-child-content` | do not pass child content (a RenderFragment) to a component | default | Standard |
|  | `blazor.remove-event-handler` | remove an event handler: @onclick="Save" | default | Standard |
|  | `blazor.remove-event-modifier` | remove @onclick:preventDefault or @onclick:stopPropagation | default | Standard |
|  | `blazor.remove-key` | remove @key | strong | Advanced |
|  | `blazor.remove-markup` | remove static text or elements | strong | Advanced |
|  | `blazor.remove-output` | do not render @expression | default | Standard |
|  | `blazor.remove-parameter` | do not pass a parameter to a component, so its default applies | default | Standard |
|  | `blazor.remove-ref` | do not set the @ref field | default | Standard |
|  | `blazor.remove-render-mode` | remove @rendermode | strong | Advanced |
|  | `blazor.remove-static-attribute` | remove a plain HTML attribute: class="total" | strong | Advanced |
|  | `blazor.should-render-false` | ShouldRender returns false | default | Standard |
|  | `blazor.should-render-true` | ShouldRender returns true | default | Standard |
|  | `blazor.skip-bind-after` | do not call the @bind:after callback | default | Standard |
|  | `blazor.skip-callback` | do not raise an EventCallback: Changed.InvokeAsync(x) → Task.CompletedTask | default | Standard |
|  | `blazor.skip-state-has-changed` | InvokeAsync(StateHasChanged) → InvokeAsync(() =\> \{ \}) | default | Standard |
| `block` | `block.remove` | \{ body \} → \{ \} (or return default) | default | Basic |
| `bool` | `bool.false-to-true`, `bool.true-to-false` | false ↔ true | default | Standard |
| `checked` | `checked.remove` | checked(x) → x | default | Standard |
| `comparison` | `comparison.culture-swap` | StringComparison.CurrentCulture ↔ InvariantCulture (with or without IgnoreCase) | strong | Advanced |
|  | `comparison.ignore-case` | StringComparison.Ordinal → OrdinalIgnoreCase (and every case-sensitive comparison) | strong | Advanced |
|  | `comparison.match-case` | StringComparison.OrdinalIgnoreCase → Ordinal (and every case-insensitive comparison) | strong | Advanced |
| `conditional` | `conditional.negate` | condition → !(condition) | default | Standard |
|  | `conditional.to-false` | condition → false | default | Standard |
|  | `conditional.to-true` | condition → true | default | Standard |
| `constant` | `constant.increment` | n → n + 1 | all | Complete |
|  | `constant.negate` | n → -n | all | Complete |
|  | `constant.to-zero` | n → 0 | strong | Advanced |
|  | `constant.zero-to-one` | 0 → 1 | strong | Advanced |
| `culture` | `culture.current-to-invariant`, `culture.invariant-to-current` | CultureInfo.CurrentCulture ↔ CultureInfo.InvariantCulture | strong | Advanced |
|  | `culture.remove-provider` | drop an IFormatProvider argument: x.ToString(c) → x.ToString() | strong | Advanced |
| `eq` | `eq.eq-to-ge` | == → \>= | strong | Advanced |
|  | `eq.eq-to-gt` | == → \> | strong | Advanced |
|  | `eq.eq-to-le` | == → \<= | strong | Advanced |
|  | `eq.eq-to-lt` | == → \< | strong | Advanced |
|  | `eq.ne-to-ge` | != → \>= | strong | Advanced |
|  | `eq.ne-to-gt` | != → \> | strong | Advanced |
|  | `eq.ne-to-le` | != → \<= | strong | Advanced |
|  | `eq.ne-to-lt` | != → \< | strong | Advanced |
| `exception` | `exception.to-base` | throw new XException(m) → throw new Exception(m) | strong | Advanced |
| `initializer` | `initializer.array-to-empty` | new T\[\] \{ 1, 2 \} → new T\[\] \{ \} | default | Standard |
|  | `initializer.collection-expression-to-empty` | \[1, 2\] → \[\] | default | Advanced |
|  | `initializer.collection-to-empty` | new T \{ 1, 2 \} → new T \{ \} | default | Standard |
|  | `initializer.empty-collection-expression-to-default` | \[\] → \[default\] | default | Advanced |
|  | `initializer.object-to-empty` | new T \{ A = 1 \} → new T \{ \} | default | Standard |
| `linq` | `linq.all-to-any`, `linq.any-to-all` | All() ↔ Any() | default | Standard |
|  | `linq.append-to-prepend`, `linq.prepend-to-append` | Append() ↔ Prepend() | default | Standard |
|  | `linq.average-to-min` | Average() → Min() | default | Standard |
|  | `linq.concat-to-except`, `linq.except-to-concat` | Concat() ↔ Except() | default | Standard |
|  | `linq.count-to-sum` | Count() → Sum() | default | Standard |
|  | `linq.elementat-to-elementatordefault`, `linq.elementatordefault-to-elementat` | ElementAt() ↔ ElementAtOrDefault() | default | Standard |
|  | `linq.first-to-firstordefault`, `linq.firstordefault-to-first` | First() ↔ FirstOrDefault() | default | Standard |
|  | `linq.first-to-last`, `linq.last-to-first` | First() ↔ Last() | default | Standard |
|  | `linq.firstordefault-to-lastordefault`, `linq.lastordefault-to-firstordefault` | FirstOrDefault() ↔ LastOrDefault() | default | Standard |
|  | `linq.intersect-to-union`, `linq.union-to-intersect` | Intersect() ↔ Union() | default | Standard |
|  | `linq.intersectby-to-unionby`, `linq.unionby-to-intersectby` | IntersectBy() ↔ UnionBy() | default | Standard |
|  | `linq.last-to-lastordefault`, `linq.lastordefault-to-last` | Last() ↔ LastOrDefault() | default | Standard |
|  | `linq.max-to-min`, `linq.min-to-max` | Max() ↔ Min() | default | Standard |
|  | `linq.maxby-to-minby`, `linq.minby-to-maxby` | MaxBy() ↔ MinBy() | default | Standard |
|  | `linq.order-to-orderdescending`, `linq.orderdescending-to-order` | Order() ↔ OrderDescending() | default | Standard |
|  | `linq.orderby-to-orderbydescending`, `linq.orderbydescending-to-orderby` | OrderBy() ↔ OrderByDescending() | default | Standard |
|  | `linq.remove-distinct` | remove Distinct() | default | Standard |
|  | `linq.remove-reverse` | remove Reverse() | default | Standard |
|  | `linq.single-to-singleordefault`, `linq.singleordefault-to-single` | Single() ↔ SingleOrDefault() | default | Standard |
|  | `linq.skip-to-take`, `linq.take-to-skip` | Skip() ↔ Take() | default | Standard |
|  | `linq.skiplast-to-takelast`, `linq.takelast-to-skiplast` | SkipLast() ↔ TakeLast() | default | Standard |
|  | `linq.skipwhile-to-takewhile`, `linq.takewhile-to-skipwhile` | SkipWhile() ↔ TakeWhile() | default | Standard |
|  | `linq.sum-to-max` | Sum() → Max() | default | Standard |
|  | `linq.thenby-to-thenbydescending`, `linq.thenbydescending-to-thenby` | ThenBy() ↔ ThenByDescending() | default | Standard |
| `logic` | `logic.xor-to-eq` | ^ → == | default | Basic |
| `math` | `math.acos-to-acosh`, `math.acosh-to-acos` | Acos() ↔ Acosh() | default | Advanced |
|  | `math.acos-to-asin`, `math.asin-to-acos` | Acos() ↔ Asin() | default | Advanced |
|  | `math.acos-to-atan`, `math.atan-to-acos` | Acos() ↔ Atan() | default | Advanced |
|  | `math.acosh-to-asinh`, `math.asinh-to-acosh` | Acosh() ↔ Asinh() | default | Advanced |
|  | `math.acosh-to-atanh`, `math.atanh-to-acosh` | Acosh() ↔ Atanh() | default | Advanced |
|  | `math.asin-to-asinh`, `math.asinh-to-asin` | Asin() ↔ Asinh() | default | Advanced |
|  | `math.asin-to-atan`, `math.atan-to-asin` | Asin() ↔ Atan() | default | Advanced |
|  | `math.asinh-to-atanh`, `math.atanh-to-asinh` | Asinh() ↔ Atanh() | default | Advanced |
|  | `math.atan-to-atanh`, `math.atanh-to-atan` | Atan() ↔ Atanh() | default | Advanced |
|  | `math.bitdecrement-to-bitincrement`, `math.bitincrement-to-bitdecrement` | BitDecrement() ↔ BitIncrement() | default | Advanced |
|  | `math.ceiling-to-floor`, `math.floor-to-ceiling` | Ceiling() ↔ Floor() | default | Advanced |
|  | `math.cos-to-cosh`, `math.cosh-to-cos` | Cos() ↔ Cosh() | default | Advanced |
|  | `math.cos-to-sin`, `math.sin-to-cos` | Cos() ↔ Sin() | default | Advanced |
|  | `math.cos-to-tan`, `math.tan-to-cos` | Cos() ↔ Tan() | default | Advanced |
|  | `math.cosh-to-sinh`, `math.sinh-to-cosh` | Cosh() ↔ Sinh() | default | Advanced |
|  | `math.cosh-to-tanh`, `math.tanh-to-cosh` | Cosh() ↔ Tanh() | default | Advanced |
|  | `math.exp-to-log`, `math.log-to-exp` | Exp() ↔ Log() | default | Advanced |
|  | `math.log-to-pow`, `math.pow-to-log` | Log() ↔ Pow() | default | Advanced |
|  | `math.max-to-min`, `math.min-to-max` | Max() ↔ Min() | default | Advanced |
|  | `math.maxmagnitude-to-minmagnitude`, `math.minmagnitude-to-maxmagnitude` | MaxMagnitude() ↔ MinMagnitude() | default | Advanced |
|  | `math.reciprocalestimate-to-reciprocalsqrtestimate`, `math.reciprocalsqrtestimate-to-reciprocalestimate` | ReciprocalEstimate() ↔ ReciprocalSqrtEstimate() | default | Advanced |
|  | `math.reciprocalsqrtestimate-to-sqrt` | ReciprocalSqrtEstimate() → Sqrt() | default | Advanced |
|  | `math.sin-to-sinh`, `math.sinh-to-sin` | Sin() ↔ Sinh() | default | Advanced |
|  | `math.sin-to-tan`, `math.tan-to-sin` | Sin() ↔ Tan() | default | Advanced |
|  | `math.sinh-to-tanh`, `math.tanh-to-sinh` | Sinh() ↔ Tanh() | default | Advanced |
|  | `math.tan-to-tanh`, `math.tanh-to-tan` | Tan() ↔ Tanh() | default | Advanced |
| `null` | `null.coalesce-left` | a ?? b → a | default | Basic |
|  | `null.coalesce-right` | a ?? b → b | default | Basic |
|  | `null.coalesce-swap` | a ?? b → b ?? a | default | Basic |
| `parallel` | `parallel.first-item-only` | Parallel.ForEach and Parallel.ForEachAsync handle only the first item | default | Standard |
|  | `parallel.ignore-failures` | the exceptions of Parallel.ForEachAsync are lost | default | Standard |
|  | `parallel.one-at-a-time` | Parallel.ForEach and Parallel.ForEachAsync run one item at a time | strong | Advanced |
| `pattern` | `pattern.and-to-or`, `pattern.or-to-and` | P and Q ↔ P or Q | default | Basic |
|  | `pattern.ge-to-gt`, `pattern.gt-to-ge` | is \>= x ↔ is \> x | default | Basic |
|  | `pattern.ge-to-lt`, `pattern.lt-to-ge` | is \>= x ↔ is \< x | default | Basic |
|  | `pattern.gt-to-le`, `pattern.le-to-gt` | is \> x ↔ is \<= x | default | Basic |
|  | `pattern.le-to-lt`, `pattern.lt-to-le` | is \<= x ↔ is \< x | default | Basic |
|  | `pattern.negate` | x is P → x is not P | default | Basic |
|  | `pattern.remove-not` | x is not P → x is P | default | Basic |
| `playwright.api` | `playwright.api.drop-filter` | locator.Filter(...), locator.And(x) and locator.Or(x) → locator | default | Standard |
|  | `playwright.api.negate-assertion` | Expect(x).ToBeVisibleAsync() ↔ Expect(x).Not.ToBeVisibleAsync() | default | Standard |
|  | `playwright.api.opposite-action` | CheckAsync() ↔ UncheckAsync() | default | Standard |
|  | `playwright.api.opposite-state` | IsVisibleAsync() ↔ IsHiddenAsync(), IsEnabledAsync() ↔ IsDisabledAsync() | default | Standard |
|  | `playwright.api.other-element` | locator.First ↔ locator.Last | default | Standard |
|  | `playwright.api.skip-action` | do not do an action that is returned or passed on: button.ClickAsync() → Task.CompletedTask | default | Standard |
| `playwright.page` | `playwright.page.break-link` | a link leads nowhere: href="/functions" | tests | tests |
|  | `playwright.page.change-label` | change an attribute that names an element: aria-label, role, data-testid, placeholder, alt, title, for | tests | tests |
|  | `playwright.page.disable-control` | a button or input is disabled | tests | tests |
|  | `playwright.page.hide-element` | an element is in the page but not visible | tests | tests |
|  | `playwright.page.lose-role` | a button or heading only looks like one: \<button\> → \<span\>, \<h1\> → \<div\> | tests | tests |
| `playwright.server` | `playwright.server.allow-anonymous` | endpoint.RequireAuthorization() → endpoint | tests | tests |
|  | `playwright.server.fail-response` | a successful answer becomes status 500: Results.Ok(x), View(), Page() | tests | tests |
|  | `playwright.server.hide-error` | an error answer becomes an empty 200: Results.NotFound(), BadRequest(), Forbid() | tests | tests |
|  | `playwright.server.redirect-home` | NavigateTo(target) → NavigateTo("/"), Redirect(target) → Redirect("/") | tests | tests |
| `property.algebra` | `property.algebra.reverse-compare` | a.CompareTo(b) → b.CompareTo(a) | tests | tests |
|  | `property.algebra.swap-arguments` | f(a, b) → f(b, a), for two arguments of one type | tests | tests |
|  | `property.algebra.swap-operands` | a - b → b - a (also /, % and string +) | tests | tests |
| `property.equality` | `property.equality.identity-hash` | GetHashCode returns the object's identity hash: equal values get different hash codes | tests | tests |
|  | `property.equality.ignore-member` | Equals ignores one of the members it compares: a && b → a && true | tests | tests |
|  | `property.equality.reference-equals` | Equals compares references instead of values | tests | tests |
| `property.metamorphic` | `property.metamorphic.swap-statements` | swap two neighbouring statements that use the same state | tests | tests |
| `property.parallel` | `property.parallel.check-then-act` | ConcurrentDictionary GetOrAdd, AddOrUpdate and TryAdd → a lookup, then a write | tests | tests |
|  | `property.parallel.interlocked-to-plain` | Interlocked.Increment(ref x) and the like → a plain read, then a write | tests | tests |
|  | `property.parallel.remove-lock` | lock (x) \{ ... \} → \{ ... \}, for a section that changes something (fails when two threads are inside) | tests | tests |
| `property.performance` | `property.performance.slow-down` | a method with a loop takes ten times as long | tests | tests |
| `property.regression` | `property.regression.midpoint-rounding` | MidpointRounding.ToEven ↔ AwayFromZero | tests | tests |
|  | `property.regression.remove-rounding` | Math.Round(x, n) → x | tests | tests |
|  | `property.regression.single-precision` | return a double → return it rounded to a float | tests | tests |
| `property.specification` | `property.specification.wrong-state` | State.A → State.B where a state is assigned, returned or passed on | tests | tests |
| `property.stateful` | `property.stateful.keep-first-value` | d\[key\] = value → d.TryAdd(key, value): a second write to a key is lost | tests | tests |
|  | `property.stateful.other-end` | add or remove at the other end of a list: Add(x) ↔ Insert(0, x), RemoveAt(0) → RemoveAt(Count - 1), AddFirst ↔ AddLast | tests | tests |
| `razorpages` | `razorpages.encode-raw` | @Html.Raw(x) → @x, which encodes the HTML in x | default | Standard |
|  | `razorpages.page-instead-of-error` | NotFound(), Forbid(), BadRequest() → Page() | default | Standard |
|  | `razorpages.redirect-instead-of-page` | Page() → RedirectToPage(): the form's values and errors are lost | default | Standard |
|  | `razorpages.remove-attribute` | remove an HTML attribute whose value has C# in it | default | Standard |
|  | `razorpages.remove-output` | do not render @expression | default | Standard |
|  | `razorpages.remove-partial` | do not render a partial view or a view component | default | Standard |
|  | `razorpages.remove-route-values` | RedirectToPage("Edit", new \{ id \}) → RedirectToPage("Edit") | default | Standard |
|  | `razorpages.remove-section` | do not define @section Name \{ ... \} | default | Standard |
|  | `razorpages.remove-static-attribute` | remove a plain HTML attribute: class="total" | strong | Advanced |
|  | `razorpages.remove-tag-helper-attribute` | do not pass an attribute to a tag helper: asp-route-id="@Model.Id" | default | Standard |
|  | `razorpages.remove-text` | remove static text | strong | Advanced |
|  | `razorpages.skip-encoding` | @text → @Html.Raw(text), which lets HTML in the text through | strong | Advanced |
|  | `razorpages.skip-redirect` | RedirectToPage("Index") → Page(): no redirect after a post | default | Standard |
|  | `razorpages.skip-tag-helper` | render an element without its tag helper: \<input asp-for="Name"\> → \<input\> | default | Standard |
| `reactiveui` | `reactiveui.bind-to-one-way` | this.Bind(...) → this.OneWayBind(...): the view model does not get what the user types | default | Standard |
|  | `reactiveui.drop-can-execute` | ReactiveCommand.Create(run, canExecute) → ReactiveCommand.Create(run) | default | Standard |
|  | `reactiveui.negate-can-execute` | ReactiveCommand.Create(run, canExecute) → ReactiveCommand.Create(run, !canExecute) | default | Standard |
|  | `reactiveui.no-initial-value` | WhenAnyValue(...) → WhenAnyValue(...).Skip(1): the current value is not sent | default | Standard |
|  | `reactiveui.only-initial-value` | WhenAnyValue(...) → WhenAnyValue(...).Take(1): later changes are not sent | default | Standard |
|  | `reactiveui.remove-suppress` | SuppressChangeNotifications() and DelayChangeNotifications() → nothing is held back | default | Standard |
|  | `reactiveui.skip-notification` | this.RaiseAndSetIfChanged(ref f, v) → f = v: PropertyChanged is not raised | default | Standard |
| `regex` | `regex.anchor-removal` | remove an anchor (^, \$, \\b, ...) | default | Advanced |
|  | `regex.class-child-removal` | remove one member of a character class (\[abc\] → \[bc\]) | default | Advanced |
|  | `regex.class-negation` | \[abc\] ↔ \[^abc\] | default | Advanced |
|  | `regex.class-range` | narrow or widen a range (\[a-z\] → \[b-z\]) | default | Advanced |
|  | `regex.class-to-any` | \[abc\] → \[\\w\\W\] | default | Advanced |
|  | `regex.group-to-noncapturing` | (a) → (?:a) | default | Advanced |
|  | `regex.lookaround-negation` | (?=a) ↔ (?!a), (?\<=a) ↔ (?\<!a) | default | Advanced |
|  | `regex.quantifier-quantity` | change a quantifier's bounds (a\{1,3\} → a\{2,3\}, a+ → a\{2,\}) | default | Advanced |
|  | `regex.quantifier-removal` | remove a quantifier (a+ → a) | default | Advanced |
|  | `regex.quantifier-to-lazy` | greedy quantifier → lazy (a+ → a+?) | default | Advanced |
|  | `regex.shorthand-negation` | \\d ↔ \\D, \\w ↔ \\W, \\s ↔ \\S | default | Advanced |
|  | `regex.shorthand-nullification` | \\d → d | default | Advanced |
|  | `regex.shorthand-to-any` | \\d → \[\\d\\D\] | default | Advanced |
|  | `regex.unicode-negation` | \\p\{L\} ↔ \\P\{L\} | default | Advanced |
| `rel` | `rel.ge-to-eq` | \>= → == | strong | Advanced |
|  | `rel.ge-to-le`, `rel.le-to-ge` | \>= ↔ \<= | strong | Advanced |
|  | `rel.ge-to-ne` | \>= → != | strong | Advanced |
|  | `rel.gt-to-eq` | \> → == | strong | Advanced |
|  | `rel.gt-to-le` | \> → \<= | default | Basic |
|  | `rel.gt-to-lt`, `rel.lt-to-gt` | \> ↔ \< | strong | Advanced |
|  | `rel.gt-to-ne` | \> → != | strong | Advanced |
|  | `rel.le-to-eq` | \<= → == | strong | Advanced |
|  | `rel.le-to-ne` | \<= → != | strong | Advanced |
|  | `rel.lt-to-eq` | \< → == | strong | Advanced |
|  | `rel.lt-to-ge` | \< → \>= | default | Basic |
|  | `rel.lt-to-ne` | \< → != | strong | Advanced |
| `return` | `return.default` | return x → return default(T) (0, false, null) | strong | Advanced |
|  | `return.empty-collection` | return xs → return an empty array or collection | strong | Advanced |
|  | `return.empty-string` | return s → return "" | strong | Advanced |
| `rx` | `rx.all-to-any`, `rx.any-to-all` | All(p) ↔ Any(p) | default | Standard |
|  | `rx.combine-latest-to-zip`, `rx.zip-to-combine-latest` | CombineLatest(a, b) ↔ Zip(a, b) | default | Standard |
|  | `rx.concat-to-merge`, `rx.merge-to-concat` | Concat(a, b) ↔ Merge(a, b) | default | Standard |
|  | `rx.debounce-to-throttle`, `rx.throttle-to-debounce` | Throttle(t) ↔ Sample(t): send while values keep coming | default | Standard |
|  | `rx.drop-completed-handler` | Subscribe(onNext, onCompleted) → Subscribe(onNext) | default | Standard |
|  | `rx.drop-error-handler` | Subscribe(onNext, onError) → Subscribe(onNext) | default | Standard |
|  | `rx.error-to-completed` | OnError(e) → OnCompleted() | default | Standard |
|  | `rx.first-to-last`, `rx.last-to-first` | FirstAsync() ↔ LastAsync() | default | Standard |
|  | `rx.leak-subscription` | subscription.DisposeWith(d) → subscription: it is never disposed | default | Standard |
|  | `rx.max-to-min`, `rx.min-to-max` | Max() ↔ Min() | default | Standard |
|  | `rx.merge-to-switch` | Merge() → Switch(), SelectMany(f) → Select(f).Switch(): drop the older inner streams | default | Standard |
|  | `rx.race-to-merge` | Amb(a, b) → Merge(a, b) | default | Standard |
|  | `rx.reduce-to-scan`, `rx.scan-to-reduce` | Aggregate(f) ↔ Scan(f): every result on the way | default | Standard |
|  | `rx.remove-append` | remove Append(x) | default | Standard |
|  | `rx.remove-catch` | remove Catch(f) and OnErrorResumeNext(x) | default | Standard |
|  | `rx.remove-debounce` | remove Throttle(t) | default | Standard |
|  | `rx.remove-default-if-empty` | remove DefaultIfEmpty(x) | default | Standard |
|  | `rx.remove-delay` | remove Delay(t) and DelaySubscription(t) | default | Standard |
|  | `rx.remove-distinct` | remove Distinct() and DistinctUntilChanged() | default | Standard |
|  | `rx.remove-filter` | remove Where(p) | default | Standard |
|  | `rx.remove-finally` | remove Finally(f) | default | Standard |
|  | `rx.remove-repeat` | remove Repeat(n) | default | Standard |
|  | `rx.remove-retry` | remove Retry(n) | default | Standard |
|  | `rx.remove-scheduler` | remove ObserveOn(s), SubscribeOn(s) and Synchronize() | strong | Advanced |
|  | `rx.remove-share` | remove Publish().RefCount(), Replay().RefCount() and Share(): every subscriber starts the source again | default | Standard |
|  | `rx.remove-start-with` | remove StartWith(x) and Prepend(x) | default | Standard |
|  | `rx.remove-take` | remove Take(n) | default | Standard |
|  | `rx.remove-take-until` | remove TakeUntil(other) | default | Standard |
|  | `rx.remove-tap` | remove Do(f) | default | Standard |
|  | `rx.remove-throttle` | remove Sample(t) | default | Standard |
|  | `rx.remove-timeout` | remove Timeout(t) | default | Standard |
|  | `rx.replay-to-publish` | Replay() → Publish(): late subscribers miss the earlier values | default | Standard |
|  | `rx.skip-last-to-take-last`, `rx.take-last-to-skip-last` | SkipLast(n) ↔ TakeLast(n) | default | Standard |
|  | `rx.skip-to-take`, `rx.take-to-skip` | Skip(n) ↔ Take(n) | default | Standard |
|  | `rx.skip-until-to-take-until`, `rx.take-until-to-skip-until` | SkipUntil(other) ↔ TakeUntil(other) | default | Standard |
|  | `rx.skip-while-to-take-while`, `rx.take-while-to-skip-while` | SkipWhile(p) ↔ TakeWhile(p) | default | Standard |
|  | `rx.switch-to-merge` | Switch() → Merge(): keep the older inner streams too | default | Standard |
|  | `rx.with-latest-from-to-combine-latest` | a.WithLatestFrom(b) → a.CombineLatest(b): b sends values too | default | Standard |
| `statement` | `statement.break-to-continue`, `statement.continue-to-break` | break ↔ continue | default | Standard |
|  | `statement.remove-break` | remove break in a loop | default | Standard |
|  | `statement.remove-continue` | remove continue | default | Standard |
|  | `statement.remove-expression` | remove an assignment, increment, await or call whose value is unused | default | Standard |
|  | `statement.remove-goto` | remove goto | default | Standard |
|  | `statement.remove-return` | remove return; | default | Standard |
|  | `statement.remove-throw` | remove throw | default | Standard |
|  | `statement.remove-void-call` | remove a call to a void method | default | Standard |
|  | `statement.remove-yield-break` | remove yield break | default | Standard |
|  | `statement.remove-yield-return` | remove yield return | default | Standard |
| `store.dispatch` | `store.dispatch.skip` | do not dispatch: () =\> dispatcher.Dispatch(action) → () =\> \{ \} | default | Standard |
|  | `store.dispatch.twice` | dispatch an action two times | strong | Advanced |
| `store.effect` | `store.effect.ignore-action` | an effect does nothing: =\> api.LoadAsync() → =\> Task.CompletedTask | default | Standard |
| `store.middleware` | `store.middleware.allow-action` | MayDispatchAction returns true | default | Standard |
|  | `store.middleware.block-action` | MayDispatchAction returns false | default | Standard |
| `store.reducer` | `store.reducer.drop-update` | a reducer keeps the old value of one member of the state | default | Standard |
|  | `store.reducer.ignore-action` | a reducer returns the state it was given | default | Standard |
| `string` | `string.elementat-to-nul` | s.ElementAt(i) → '\\0' | default | Advanced |
|  | `string.empty-field-to-filled` | string.Empty → "mutate.net" | default | Standard |
|  | `string.empty-to-filled` | "" → "mutate.net" | default | Standard |
|  | `string.endswith-to-startswith`, `string.startswith-to-endswith` | EndsWith() ↔ StartsWith() | default | Advanced |
|  | `string.indexof-to-lastindexof`, `string.lastindexof-to-indexof` | IndexOf() ↔ LastIndexOf() | default | Advanced |
|  | `string.indexofany-to-lastindexofany`, `string.lastindexofany-to-indexofany` | IndexOfAny() ↔ LastIndexOfAny() | default | Advanced |
|  | `string.interpolated-to-empty` | \$"..." → "" | default | Standard |
|  | `string.isnullor-to-null-check` | string.IsNullOrEmpty(s) → s is null | default | Standard |
|  | `string.isnullorempty-to-empty-check` | string.IsNullOrEmpty(s) → s == "" | default | Standard |
|  | `string.isnullorwhitespace-to-blank-check` | string.IsNullOrWhiteSpace(s) → s?.Trim() == "" | default | Standard |
|  | `string.isnullorwhitespace-to-isnullorempty` | string.IsNullOrWhiteSpace(s) → string.IsNullOrEmpty(s) | default | Standard |
|  | `string.padleft-to-padright`, `string.padright-to-padleft` | PadLeft() ↔ PadRight() | default | Advanced |
|  | `string.substring-to-empty` | s.Substring(i) → "" | default | Advanced |
|  | `string.to-empty` | "text" → "" | default | Standard |
|  | `string.tolower-to-toupper`, `string.toupper-to-tolower` | ToLower() ↔ ToUpper() | default | Advanced |
|  | `string.tolowerinvariant-to-toupperinvariant`, `string.toupperinvariant-to-tolowerinvariant` | ToLowerInvariant() ↔ ToUpperInvariant() | default | Advanced |
|  | `string.trim-to-empty` | s.Trim() → "" | default | Advanced |
|  | `string.trimend-to-trimstart`, `string.trimstart-to-trimend` | TrimEnd() ↔ TrimStart() | default | Advanced |
| `switch` | `switch.remove-arm` | remove a switch expression arm (not the discard arm) | strong | Advanced |
|  | `switch.remove-section` | remove a switch statement section (not the default section) | strong | Advanced |
| `time` | `time.add-negate` | d.AddDays(n) → d.AddDays(-n) | strong | Advanced |
|  | `time.add-to-subtract`, `time.subtract-to-add` | d.Add(t) ↔ d.Subtract(t) | strong | Advanced |
| `unary` | `unary.plus-to-minus` | +x → -x | default | Standard |
|  | `unary.postdec-to-postinc`, `unary.postinc-to-postdec` | x-- ↔ x++ | default | Standard |
|  | `unary.predec-to-preinc`, `unary.preinc-to-predec` | --x ↔ ++x | default | Standard |
|  | `unary.remove-bitwise-not` | \~x → x | default | Standard |
| `with` | `with.remove` | x with \{ A = 1 \} → x | strong | Advanced |
<!-- /mutators -->

### IL mutators

With `--il generated`, code that has no C# source to change (source-generated code) is mutated in the compiled assembly.
With `--il all`, every method is mutated there instead of in source.

<!-- mutators:il -->
| Kind | Id | Change |
| --- | --- | --- |
| `il.arith` | `il.arith.add-to-sub`, `il.arith.sub-to-add` | IL: add ↔ sub (also the overflow-checked forms) |
|  | `il.arith.div-to-mul`, `il.arith.mul-to-div` | IL: div ↔ mul |
|  | `il.arith.rem-to-mul` | IL: rem → mul |
| `il.bitwise` | `il.bitwise.and-to-or`, `il.bitwise.or-to-and` | IL: and ↔ or |
|  | `il.bitwise.shl-to-shr`, `il.bitwise.shr-to-shl` | IL: shl ↔ shr |
|  | `il.bitwise.xor-to-and` | IL: xor → and |
| `il.boolean` | `il.boolean.false-to-true`, `il.boolean.true-to-false` | IL: a false constant ↔ true |
| `il.branch` | `il.branch.eq-to-ne`, `il.branch.ne-to-eq` | IL conditional branch (beq, bne, blt, ble, bgt, bge): == ↔ != |
|  | `il.branch.false-to-true`, `il.branch.true-to-false` | IL: brfalse ↔ brtrue (the branch's condition negated) |
|  | `il.branch.ge-to-gt`, `il.branch.gt-to-ge` | IL conditional branch (beq, bne, blt, ble, bgt, bge): \>= ↔ \> |
|  | `il.branch.ge-to-lt`, `il.branch.lt-to-ge` | IL conditional branch (beq, bne, blt, ble, bgt, bge): \>= ↔ \< |
|  | `il.branch.gt-to-le`, `il.branch.le-to-gt` | IL conditional branch (beq, bne, blt, ble, bgt, bge): \> ↔ \<= |
|  | `il.branch.le-to-lt`, `il.branch.lt-to-le` | IL conditional branch (beq, bne, blt, ble, bgt, bge): \<= ↔ \< |
| `il.compare` | `il.compare.eq-to-ne`, `il.compare.ne-to-eq` | IL comparison (ceq, cgt, clt and their negations): == ↔ != |
|  | `il.compare.ge-to-gt`, `il.compare.gt-to-ge` | IL comparison (ceq, cgt, clt and their negations): \>= ↔ \> |
|  | `il.compare.ge-to-lt`, `il.compare.lt-to-ge` | IL comparison (ceq, cgt, clt and their negations): \>= ↔ \< |
|  | `il.compare.gt-to-le`, `il.compare.le-to-gt` | IL comparison (ceq, cgt, clt and their negations): \> ↔ \<= |
|  | `il.compare.le-to-lt`, `il.compare.lt-to-le` | IL comparison (ceq, cgt, clt and their negations): \<= ↔ \< |
| `il.number` | `il.number.increment` | IL: a number constant n → n + 1 |
| `il.string` | `il.string.empty-to-text` | IL: "" → "mutate.net" |
|  | `il.string.to-empty` | IL: a string constant → "" |
<!-- /mutators -->

## F#

The [Common Mutators](#common-mutators), and these. F# has every C# mutator whose syntax exists in F#, under the same
id: `List.head` → `List.last` is `linq.first-to-last`, as `First()` → `Last()` is. How they are placed and what is left
alone is in [fsharp.md](fsharp.md).

<!-- mutators:fsharp -->
| Kind | Id | Change | Profile | Level |
| --- | --- | --- | --- | --- |
| `argument` | `argument.remove-optional` | drop an argument to an optional parameter: M(a, b) → M(a) | strong | Advanced |
| `async` | `async.configure-await-capture` | ConfigureAwait(false) → resume on the caller's context (always, when a context is captured) | default | Standard |
|  | `async.configure-await-release` | ConfigureAwait(true) → resume off the caller's context (always on the thread pool when a context is captured) | default | Standard |
|  | `async.whenall-to-whenany`, `async.whenany-to-whenall` | Task.WhenAll() ↔ Task.WhenAny() | default | Standard |
| `bit` | `bit.xor-to-not` | a ^^^ b → \~\~\~(a ^^^ b) | default | Basic |
| `block` | `block.remove` | \{ body \} → () (or the default value) | default | Basic |
| `bool` | `bool.false-to-true`, `bool.true-to-false` | false ↔ true | default | Standard |
| `checked` | `checked.remove` | Checked.int x → int x (and the Checked operators) | default | Standard |
| `collection` | `collection.array-to-empty` | \[\| a; b \|\] → \[\|\|\] | default | Standard |
|  | `collection.empty-array-to-default` | \[\|\|\] → \[\| Unchecked.defaultof\<\_\> \|\] | default | Standard |
|  | `collection.empty-list-to-default` | \[\] → \[ Unchecked.defaultof\<\_\> \] | default | Standard |
|  | `collection.list-to-empty` | \[ a; b \] → \[\] | default | Standard |
| `comparison` | `comparison.culture-swap` | StringComparison.CurrentCulture ↔ InvariantCulture (with or without IgnoreCase) | strong | Advanced |
|  | `comparison.ignore-case` | StringComparison.Ordinal → OrdinalIgnoreCase (and every case-sensitive comparison) | strong | Advanced |
|  | `comparison.match-case` | StringComparison.OrdinalIgnoreCase → Ordinal (and every case-insensitive comparison) | strong | Advanced |
| `conditional` | `conditional.negate` | if c then → if not (c) then | default | Standard |
|  | `conditional.to-false` | condition → false | default | Standard |
|  | `conditional.to-true` | condition → true | default | Standard |
| `constant` | `constant.increment` | n → n + 1 | all | Complete |
|  | `constant.negate` | n → -n | all | Complete |
| `culture` | `culture.current-to-invariant`, `culture.invariant-to-current` | CultureInfo.CurrentCulture ↔ CultureInfo.InvariantCulture | strong | Advanced |
|  | `culture.remove-provider` | drop an IFormatProvider argument: x.ToString(c) → x.ToString() | strong | Advanced |
| `eq` | `eq.eq-to-ge` | = → \>= | strong | Advanced |
|  | `eq.eq-to-gt` | = → \> | strong | Advanced |
|  | `eq.eq-to-le` | = → \<= | strong | Advanced |
|  | `eq.eq-to-lt` | = → \< | strong | Advanced |
|  | `eq.ne-to-ge` | \<\> → \>= | strong | Advanced |
|  | `eq.ne-to-gt` | \<\> → \> | strong | Advanced |
|  | `eq.ne-to-le` | \<\> → \<= | strong | Advanced |
|  | `eq.ne-to-lt` | \<\> → \< | strong | Advanced |
| `exception` | `exception.to-base` | raise (XException m) → raise (Exception m), invalidOp m → failwith m | strong | Advanced |
| `initializer` | `initializer.object-to-empty` | T(A = 1) → T(), where A is a property | default | Standard |
| `linq` | `linq.all-to-any`, `linq.any-to-all` | List.forall, All() ↔ List.exists, Any() | default | Standard |
|  | `linq.append-to-prepend`, `linq.prepend-to-append` | Append() ↔ Prepend() | default | Standard |
|  | `linq.average-to-min` | List.average, Average() → Min() | default | Standard |
|  | `linq.concat-to-except`, `linq.except-to-concat` | List.append, Concat() ↔ Except() | default | Standard |
|  | `linq.count-to-sum` | List.length, Count() → Sum() | default | Standard |
|  | `linq.elementat-to-elementatordefault`, `linq.elementatordefault-to-elementat` | List.item, ElementAt() ↔ ElementAtOrDefault() | default | Standard |
|  | `linq.first-to-firstordefault`, `linq.firstordefault-to-first` | List.head, First() ↔ FirstOrDefault() | default | Standard |
|  | `linq.first-to-last`, `linq.last-to-first` | List.head, First() ↔ List.last, Last() | default | Standard |
|  | `linq.firstordefault-to-lastordefault`, `linq.lastordefault-to-firstordefault` | List.tryHead, FirstOrDefault() ↔ List.tryLast, LastOrDefault() | default | Standard |
|  | `linq.intersect-to-union`, `linq.union-to-intersect` | Set.intersect, Intersect() ↔ Set.union, Union() | default | Standard |
|  | `linq.intersectby-to-unionby`, `linq.unionby-to-intersectby` | IntersectBy() ↔ UnionBy() | default | Standard |
|  | `linq.last-to-lastordefault`, `linq.lastordefault-to-last` | List.last, Last() ↔ LastOrDefault() | default | Standard |
|  | `linq.max-to-min`, `linq.min-to-max` | List.max, Max() ↔ List.min, Min() | default | Standard |
|  | `linq.maxby-to-minby`, `linq.minby-to-maxby` | List.maxBy, MaxBy() ↔ List.minBy, MinBy() | default | Standard |
|  | `linq.order-to-orderdescending`, `linq.orderdescending-to-order` | List.sort, Order() ↔ List.sortDescending, OrderDescending() | default | Standard |
|  | `linq.orderby-to-orderbydescending`, `linq.orderbydescending-to-orderby` | List.sortBy, OrderBy() ↔ List.sortByDescending, OrderByDescending() | default | Standard |
|  | `linq.remove-distinct` | remove List.distinct, Distinct() | default | Standard |
|  | `linq.remove-reverse` | remove List.rev, Reverse() | default | Standard |
|  | `linq.single-to-singleordefault`, `linq.singleordefault-to-single` | List.exactlyOne, Single() ↔ SingleOrDefault() | default | Standard |
|  | `linq.skip-to-take`, `linq.take-to-skip` | List.skip, Skip() ↔ List.take, Take() | default | Standard |
|  | `linq.skiplast-to-takelast`, `linq.takelast-to-skiplast` | SkipLast() ↔ TakeLast() | default | Standard |
|  | `linq.skipwhile-to-takewhile`, `linq.takewhile-to-skipwhile` | List.skipWhile, SkipWhile() ↔ List.takeWhile, TakeWhile() | default | Standard |
|  | `linq.sum-to-max` | List.sum, Sum() → Max() | default | Standard |
|  | `linq.thenby-to-thenbydescending`, `linq.thenbydescending-to-thenby` | ThenBy() ↔ ThenByDescending() | default | Standard |
| `math` | `math.acos-to-acosh`, `math.acosh-to-acos` | Acos() ↔ Acosh() | default | Advanced |
|  | `math.acos-to-asin`, `math.asin-to-acos` | acos, Math.Acos() ↔ asin, Math.Asin() | default | Advanced |
|  | `math.acos-to-atan`, `math.atan-to-acos` | acos, Math.Acos() ↔ atan, Math.Atan() | default | Advanced |
|  | `math.acosh-to-asinh`, `math.asinh-to-acosh` | Acosh() ↔ Asinh() | default | Advanced |
|  | `math.acosh-to-atanh`, `math.atanh-to-acosh` | Acosh() ↔ Atanh() | default | Advanced |
|  | `math.asin-to-asinh`, `math.asinh-to-asin` | Asin() ↔ Asinh() | default | Advanced |
|  | `math.asin-to-atan`, `math.atan-to-asin` | asin, Math.Asin() ↔ atan, Math.Atan() | default | Advanced |
|  | `math.asinh-to-atanh`, `math.atanh-to-asinh` | Asinh() ↔ Atanh() | default | Advanced |
|  | `math.atan-to-atanh`, `math.atanh-to-atan` | Atan() ↔ Atanh() | default | Advanced |
|  | `math.bitdecrement-to-bitincrement`, `math.bitincrement-to-bitdecrement` | BitDecrement() ↔ BitIncrement() | default | Advanced |
|  | `math.ceiling-to-floor`, `math.floor-to-ceiling` | ceil, Math.Ceiling() ↔ floor, Math.Floor() | default | Advanced |
|  | `math.cos-to-cosh`, `math.cosh-to-cos` | cos, Math.Cos() ↔ cosh, Math.Cosh() | default | Advanced |
|  | `math.cos-to-sin`, `math.sin-to-cos` | cos, Math.Cos() ↔ sin, Math.Sin() | default | Advanced |
|  | `math.cos-to-tan`, `math.tan-to-cos` | cos, Math.Cos() ↔ tan, Math.Tan() | default | Advanced |
|  | `math.cosh-to-sinh`, `math.sinh-to-cosh` | cosh, Math.Cosh() ↔ sinh, Math.Sinh() | default | Advanced |
|  | `math.cosh-to-tanh`, `math.tanh-to-cosh` | cosh, Math.Cosh() ↔ tanh, Math.Tanh() | default | Advanced |
|  | `math.exp-to-log`, `math.log-to-exp` | exp, Math.Exp() ↔ log, Math.Log() | default | Advanced |
|  | `math.log-to-pow`, `math.pow-to-log` | Log() ↔ Pow() | default | Advanced |
|  | `math.max-to-min`, `math.min-to-max` | max, Math.Max() ↔ min, Math.Min() | default | Advanced |
|  | `math.maxmagnitude-to-minmagnitude`, `math.minmagnitude-to-maxmagnitude` | MaxMagnitude() ↔ MinMagnitude() | default | Advanced |
|  | `math.reciprocalestimate-to-reciprocalsqrtestimate`, `math.reciprocalsqrtestimate-to-reciprocalestimate` | ReciprocalEstimate() ↔ ReciprocalSqrtEstimate() | default | Advanced |
|  | `math.reciprocalsqrtestimate-to-sqrt` | ReciprocalSqrtEstimate() → Sqrt() | default | Advanced |
|  | `math.sin-to-sinh`, `math.sinh-to-sin` | sin, Math.Sin() ↔ sinh, Math.Sinh() | default | Advanced |
|  | `math.sin-to-tan`, `math.tan-to-sin` | sin, Math.Sin() ↔ tan, Math.Tan() | default | Advanced |
|  | `math.sinh-to-tanh`, `math.tanh-to-sinh` | sinh, Math.Sinh() ↔ tanh, Math.Tanh() | default | Advanced |
|  | `math.tan-to-tanh`, `math.tanh-to-tan` | tan, Math.Tan() ↔ tanh, Math.Tanh() | default | Advanced |
| `null` | `null.coalesce-left` | defaultArg a b, Option.defaultValue b a → Option.get a | default | Basic |
|  | `null.coalesce-right` | defaultArg a b, Option.defaultValue b a → b | default | Basic |
| `number` | `number.to-zero` | a number literal → 0 | default | Standard |
|  | `number.zero-to-one` | 0 → 1 | default | Standard |
| `parallel` | `parallel.first-item-only` | Parallel.ForEach and Parallel.ForEachAsync handle only the first item | default | Standard |
|  | `parallel.ignore-failures` | the exceptions of Parallel.ForEachAsync are lost | default | Standard |
|  | `parallel.one-at-a-time` | Parallel.ForEach and Parallel.ForEachAsync run one item at a time | strong | Advanced |
| `pattern` | `pattern.and-to-or`, `pattern.or-to-and` | \| P & Q ↔ \| P \| Q | default | Basic |
|  | `pattern.negate` | x :? T → not (x :? T) | default | Basic |
| `regex` | `regex.anchor-removal` | remove an anchor (^, \$, \\b, ...) | default | Advanced |
|  | `regex.class-child-removal` | remove one member of a character class (\[abc\] → \[bc\]) | default | Advanced |
|  | `regex.class-negation` | \[abc\] ↔ \[^abc\] | default | Advanced |
|  | `regex.class-range` | narrow or widen a range (\[a-z\] → \[b-z\]) | default | Advanced |
|  | `regex.class-to-any` | \[abc\] → \[\\w\\W\] | default | Advanced |
|  | `regex.group-to-noncapturing` | (a) → (?:a) | default | Advanced |
|  | `regex.lookaround-negation` | (?=a) ↔ (?!a), (?\<=a) ↔ (?\<!a) | default | Advanced |
|  | `regex.quantifier-quantity` | change a quantifier's bounds (a\{1,3\} → a\{2,3\}, a+ → a\{2,\}) | default | Advanced |
|  | `regex.quantifier-removal` | remove a quantifier (a+ → a) | default | Advanced |
|  | `regex.quantifier-to-lazy` | greedy quantifier → lazy (a+ → a+?) | default | Advanced |
|  | `regex.shorthand-negation` | \\d ↔ \\D, \\w ↔ \\W, \\s ↔ \\S | default | Advanced |
|  | `regex.shorthand-nullification` | \\d → d | default | Advanced |
|  | `regex.shorthand-to-any` | \\d → \[\\d\\D\] | default | Advanced |
|  | `regex.unicode-negation` | \\p\{L\} ↔ \\P\{L\} | default | Advanced |
| `rel` | `rel.ge-to-eq` | \>= → = | strong | Advanced |
|  | `rel.ge-to-le`, `rel.le-to-ge` | \>= ↔ \<= | strong | Advanced |
|  | `rel.ge-to-ne` | \>= → \<\> | strong | Advanced |
|  | `rel.gt-to-eq` | \> → = | strong | Advanced |
|  | `rel.gt-to-le` | \> → \<= | default | Basic |
|  | `rel.gt-to-lt`, `rel.lt-to-gt` | \> ↔ \< | strong | Advanced |
|  | `rel.gt-to-ne` | \> → \<\> | strong | Advanced |
|  | `rel.le-to-eq` | \<= → = | strong | Advanced |
|  | `rel.le-to-ne` | \<= → \<\> | strong | Advanced |
|  | `rel.lt-to-eq` | \< → = | strong | Advanced |
|  | `rel.lt-to-ge` | \< → \>= | default | Basic |
|  | `rel.lt-to-ne` | \< → \<\> | strong | Advanced |
| `return` | `return.default` | the returned value → the default of its type (0, false, None) | strong | Advanced |
|  | `return.empty-collection` | a returned list, array, seq, set, map or .NET collection → an empty one | strong | Advanced |
|  | `return.empty-string` | a returned string → "" | strong | Advanced |
| `rx` | `rx.all-to-any`, `rx.any-to-all` | All(p) ↔ Any(p) | default | Standard |
|  | `rx.combine-latest-to-zip`, `rx.zip-to-combine-latest` | CombineLatest(a, b) ↔ Zip(a, b) | default | Standard |
|  | `rx.concat-to-merge`, `rx.merge-to-concat` | Concat(a, b) ↔ Merge(a, b) | default | Standard |
|  | `rx.debounce-to-throttle`, `rx.throttle-to-debounce` | Throttle(t) ↔ Sample(t): send while values keep coming | default | Standard |
|  | `rx.drop-completed-handler` | Subscribe(onNext, onCompleted) → Subscribe(onNext) | default | Standard |
|  | `rx.drop-error-handler` | Subscribe(onNext, onError) → Subscribe(onNext) | default | Standard |
|  | `rx.error-to-completed` | OnError(e) → OnCompleted() | default | Standard |
|  | `rx.first-to-last`, `rx.last-to-first` | FirstAsync() ↔ LastAsync() | default | Standard |
|  | `rx.leak-subscription` | subscription.DisposeWith(d) → subscription: it is never disposed | default | Standard |
|  | `rx.max-to-min`, `rx.min-to-max` | Max() ↔ Min() | default | Standard |
|  | `rx.merge-to-switch` | Merge() → Switch(), SelectMany(f) → Select(f).Switch(): drop the older inner streams | default | Standard |
|  | `rx.race-to-merge` | Amb(a, b) → Merge(a, b) | default | Standard |
|  | `rx.reduce-to-scan`, `rx.scan-to-reduce` | Aggregate(f) ↔ Scan(f): every result on the way | default | Standard |
|  | `rx.remove-append` | remove Append(x) | default | Standard |
|  | `rx.remove-catch` | remove Catch(f) and OnErrorResumeNext(x) | default | Standard |
|  | `rx.remove-debounce` | remove Throttle(t) | default | Standard |
|  | `rx.remove-default-if-empty` | remove DefaultIfEmpty(x) | default | Standard |
|  | `rx.remove-delay` | remove Delay(t) and DelaySubscription(t) | default | Standard |
|  | `rx.remove-distinct` | remove Distinct() and DistinctUntilChanged() | default | Standard |
|  | `rx.remove-filter` | remove Where(p) | default | Standard |
|  | `rx.remove-finally` | remove Finally(f) | default | Standard |
|  | `rx.remove-repeat` | remove Repeat(n) | default | Standard |
|  | `rx.remove-retry` | remove Retry(n) | default | Standard |
|  | `rx.remove-scheduler` | remove ObserveOn(s), SubscribeOn(s) and Synchronize() | strong | Advanced |
|  | `rx.remove-share` | remove Publish().RefCount(), Replay().RefCount() and Share(): every subscriber starts the source again | default | Standard |
|  | `rx.remove-start-with` | remove StartWith(x) and Prepend(x) | default | Standard |
|  | `rx.remove-take` | remove Take(n) | default | Standard |
|  | `rx.remove-take-until` | remove TakeUntil(other) | default | Standard |
|  | `rx.remove-tap` | remove Do(f) | default | Standard |
|  | `rx.remove-throttle` | remove Sample(t) | default | Standard |
|  | `rx.remove-timeout` | remove Timeout(t) | default | Standard |
|  | `rx.replay-to-publish` | Replay() → Publish(): late subscribers miss the earlier values | default | Standard |
|  | `rx.skip-last-to-take-last`, `rx.take-last-to-skip-last` | SkipLast(n) ↔ TakeLast(n) | default | Standard |
|  | `rx.skip-to-take`, `rx.take-to-skip` | Skip(n) ↔ Take(n) | default | Standard |
|  | `rx.skip-until-to-take-until`, `rx.take-until-to-skip-until` | SkipUntil(other) ↔ TakeUntil(other) | default | Standard |
|  | `rx.skip-while-to-take-while`, `rx.take-while-to-skip-while` | SkipWhile(p) ↔ TakeWhile(p) | default | Standard |
|  | `rx.switch-to-merge` | Switch() → Merge(): keep the older inner streams too | default | Standard |
|  | `rx.with-latest-from-to-combine-latest` | a.WithLatestFrom(b) → a.CombineLatest(b): b sends values too | default | Standard |
| `statement` | `statement.remove-expression` | remove an assignment, a do! or a call piped to ignore | default | Standard |
|  | `statement.remove-throw` | remove a raise, failwith, invalidArg, invalidOp or nullArg in statement position | default | Standard |
|  | `statement.remove-void-call` | remove a call that returns unit | default | Standard |
|  | `statement.remove-yield-return` | remove a yield or yield! | default | Standard |
| `store.dispatch` | `store.dispatch.twice` | dispatch an action two times | strong | Advanced |
| `store.effect` | `store.effect.drop-command` | model, Cmd.ofMsg m → model, Cmd.none | default | Standard |
|  | `store.effect.ignore-action` | an effect does nothing: it returns Task.CompletedTask | default | Standard |
| `store.middleware` | `store.middleware.allow-action` | MayDispatchAction returns true | default | Standard |
|  | `store.middleware.block-action` | MayDispatchAction returns false | default | Standard |
| `store.reducer` | `store.reducer.drop-update` | a reducer or an Elmish update keeps the old value of one field of the state | default | Standard |
|  | `store.reducer.ignore-action` | a reducer or an Elmish update returns the state it was given | default | Standard |
| `string` | `string.elementat-to-nul` | s.ElementAt i → '\\000' | default | Advanced |
|  | `string.empty-field-to-filled` | String.Empty → "mutate.net" | default | Standard |
|  | `string.empty-to-filled` | "" → "mutate.net" | default | Standard |
|  | `string.endswith-to-startswith`, `string.startswith-to-endswith` | EndsWith() ↔ StartsWith() | default | Advanced |
|  | `string.indexof-to-lastindexof`, `string.lastindexof-to-indexof` | IndexOf() ↔ LastIndexOf() | default | Advanced |
|  | `string.indexofany-to-lastindexofany`, `string.lastindexofany-to-indexofany` | IndexOfAny() ↔ LastIndexOfAny() | default | Advanced |
|  | `string.interpolated-to-empty` | \$"..." → "" | default | Standard |
|  | `string.isnullor-to-null-check` | String.IsNullOrEmpty s → isNull s | default | Standard |
|  | `string.isnullorempty-to-empty-check` | String.IsNullOrEmpty s → s = "" | default | Standard |
|  | `string.isnullorwhitespace-to-blank-check` | String.IsNullOrWhiteSpace s → s is not null and s.Trim() = "" | default | Standard |
|  | `string.isnullorwhitespace-to-isnullorempty` | String.IsNullOrWhiteSpace s → String.IsNullOrEmpty s | default | Standard |
|  | `string.padleft-to-padright`, `string.padright-to-padleft` | PadLeft() ↔ PadRight() | default | Advanced |
|  | `string.substring-to-empty` | s.Substring i → "" | default | Advanced |
|  | `string.to-empty` | "text" → "" | default | Standard |
|  | `string.tolower-to-toupper`, `string.toupper-to-tolower` | ToLower() ↔ ToUpper() | default | Advanced |
|  | `string.tolowerinvariant-to-toupperinvariant`, `string.toupperinvariant-to-tolowerinvariant` | ToLowerInvariant() ↔ ToUpperInvariant() | default | Advanced |
|  | `string.trim-to-empty` | s.Trim() → "" | default | Advanced |
|  | `string.trimend-to-trimstart`, `string.trimstart-to-trimend` | TrimEnd() ↔ TrimStart() | default | Advanced |
| `switch` | `switch.remove-arm` | remove a match arm (not the \_ arm) | strong | Advanced |
| `time` | `time.add-negate` | d.AddDays n → d.AddDays -n | strong | Advanced |
|  | `time.add-to-subtract`, `time.subtract-to-add` | d.Add t ↔ d.Subtract t | strong | Advanced |
| `unary` | `unary.plus-to-minus` | +x → -x | default | Standard |
|  | `unary.remove-bitwise-not` | \~\~\~x → x | default | Standard |
| `with` | `with.remove` | \{ x with A = 1 \} → x | strong | Advanced |
<!-- /mutators -->

### C# mutators F# does not have

| C# mutators | Why F# has none |
| --- | --- |
| `assign.*` | F# has no compound assignment. The operator in `x <- x + 1` is mutated by `arith.*` and `bit.*`. |
| `unary.preinc-to-predec`, `unary.predec-to-preinc`, `unary.postinc-to-postdec`, `unary.postdec-to-postinc` | F# has no `++` or `--`. |
| `bit.shl-to-ushr`, `bit.shr-to-ushr`, `bit.ushr-to-shl`, `bit.ushr-to-shr` | F# has no unsigned shift: its `>>>` is C#'s `>>`. |
| `logic.xor-to-eq` | F# has no `^` on booleans. People write `a <> b`, which `eq.ne-to-eq` changes. |
| `null.coalesce-swap` | In `defaultArg a b` the two sides have different types (`'T option` and `'T`), so they cannot trade places. |
| `statement.remove-return`, `statement.remove-break`, `statement.remove-continue`, `statement.remove-goto`, `statement.remove-yield-break`, `statement.break-to-continue`, `statement.continue-to-break` | F# has none of these statements. |
| `pattern.lt-to-le`, `pattern.lt-to-ge`, `pattern.le-to-lt`, `pattern.le-to-gt`, `pattern.gt-to-ge`, `pattern.gt-to-le`, `pattern.ge-to-gt`, `pattern.ge-to-lt` | F# has no relational patterns. A `when` guard does their work, and `rel.*` changes it. |
| `pattern.remove-not` | F# has no `not` pattern. `not (x :? T)` is changed by `logic.remove-not`. |
| `switch.remove-section` | F# has one `match`, not two kinds of switch: `switch.remove-arm` covers it. |
| `initializer.array-to-empty`, `initializer.collection-to-empty`, `initializer.collection-expression-to-empty`, `initializer.empty-collection-expression-to-default` | F# writes collections as `[ ... ]` and `[\| ... \|]`: the `collection.*` mutators change those the same way. |
| `constant.zero-to-one`, `constant.to-zero` | F# has the same changes as `number.zero-to-one` and `number.to-zero`, in the default profile. |
| `il.*` | `--il` reads C# projects only. |
| `blazor.*` | Razor components (`.razor` files) are C#. |
| `razorpages.*` | Razor Pages and views (`.cshtml` files) are C#. |
| `arch.*` | Finding the source of a type uses Roslyn, which reads C# only. In a run over an F# project architecture tests are left out. |
| `playwright.*` | Razor components, ASP.NET Core endpoints and Playwright calls are read from C# syntax. The shorter wait of `--playwright-timeout-ms` works for Playwright tests of an F# project too. |
| `store.dispatch.skip` | `statement.remove-void-call` covers it: in F# the call in `fun () -> dispatcher.Dispatch action` is one it removes. |
| `reactiveui.*` | ReactiveUI's view models are written with attributes and overloads made for C#, and its source generators run in C# projects only. The `rx.*` mutators work on the streams of an F# view model. |
| `property.*` | Written for C# syntax. FsCheck tests of an F# project run, with the ordinary F# mutators. |

## JavaScript and TypeScript

The [Common Mutators](#common-mutators), and these.

<!-- mutators:javascript -->
| Kind | Id | Change |
| --- | --- | --- |
| `array` | `array.empty-to-filled` | \[\] → \["mutate.net"\] |
|  | `array.to-empty` | \[a, b\] → \[\] |
| `arrow` | `arrow.to-undefined` | () =\> x → () =\> undefined |
| `assign` | `assign.add-to-sub`, `assign.sub-to-add` | += ↔ -= |
|  | `assign.and-to-or`, `assign.or-to-and` | &&= ↔ \|\|= |
|  | `assign.coalesce-to-and` | ??= → &&= |
|  | `assign.div-to-mul`, `assign.mul-to-div` | /= ↔ \*= |
|  | `assign.mod-to-mul` | %= → \*= |
| `block` | `block.removal` | empty a function, if, else, loop or try body |
| `bool` | `bool.false-to-true`, `bool.true-to-false` | false ↔ true |
| `cond` | `cond.to-false` | condition → false |
|  | `cond.to-true` | condition → true |
| `eq` | `eq.strict-eq-to-ne` | === → !== |
|  | `eq.strict-ne-to-eq` | !== → === |
| `logic` | `logic.coalesce-to-and` | ?? → && |
| `method` | `method.filter-removal` | xs.filter(f) → xs |
|  | `method.removal` | xs.sort(), s.trim(), xs.slice(1), ... to the receiver |
|  | `method.swap` | some/every, startsWith/endsWith, min/max, ... swapped |
| `object` | `object.to-empty` | \{ a: 1 \} → \{\} |
| `optional` | `optional.removal` | a?.b → a.b |
| `regex` | `regex.anchor-removal` | remove an anchor (^, \$, \\b, \\B) |
|  | `regex.class-child-removal` | remove one member of a character class (\[abc\] → \[bc\]) |
|  | `regex.class-negation` | \[abc\] → \[^abc\] and back |
|  | `regex.class-range` | narrow or widen a range (\[a-z\] → \[b-z\]) |
|  | `regex.class-to-any` | \[abc\] → \[\\w\\W\] |
|  | `regex.group-to-noncapturing` | (a) → (?:a) |
|  | `regex.lookaround-negation` | (?=a) → (?!a), (?\<=a) → (?\<!a) and back |
|  | `regex.quantifier-quantity` | change a quantifier's bounds (a\{1,3\} to a\{2,3\}, a+ to a\{2,\}) |
|  | `regex.quantifier-removal` | remove a quantifier (a+ to a) |
|  | `regex.quantifier-to-lazy` | greedy quantifier → lazy (a+ to a+?) |
|  | `regex.shorthand-negation` | \\d → \\D, \\w → \\W, \\s → \\S and back |
|  | `regex.shorthand-nullification` | \\d → d |
|  | `regex.shorthand-to-any` | \\d → \[\\d\\D\] |
|  | `regex.unicode-negation` | \\p\{L\} → \\P\{L\} and back (u and v flags) |
| `rel` | `rel.gt-to-le` | \> → \<= |
|  | `rel.lt-to-ge` | \< → \>= |
| `rx` | `rx.combine-latest-to-zip`, `rx.zip-to-combine-latest` | combineLatest(\[a, b\]) ↔ zip(\[a, b\]) |
|  | `rx.concat-to-merge` | concat(a, b) → merge(a, b), concatMap(f) → mergeMap(f) |
|  | `rx.debounce-to-throttle`, `rx.throttle-to-debounce` | debounceTime(t) ↔ throttleTime(t): send while values keep coming |
|  | `rx.drop-completed-handler` | subscribe(\{ next, complete \}) → subscribe(\{ next \}) |
|  | `rx.drop-error-handler` | subscribe(\{ next, error \}) → subscribe(\{ next \}) |
|  | `rx.error-to-completed` | subject.error(e) → subject.complete() |
|  | `rx.exhaust-to-merge` | exhaustMap(f) → mergeMap(f): do not skip values while an inner stream runs |
|  | `rx.first-to-last`, `rx.last-to-first` | first() ↔ last() |
|  | `rx.max-to-min`, `rx.min-to-max` | max() ↔ min() |
|  | `rx.merge-to-concat` | merge(a, b) → concat(a, b), mergeMap(f) → concatMap(f) |
|  | `rx.merge-to-switch`, `rx.switch-to-merge` | mergeMap(f) ↔ switchMap(f): drop the older inner streams |
|  | `rx.race-to-merge` | race(a, b) → merge(a, b) |
|  | `rx.reduce-to-scan`, `rx.scan-to-reduce` | reduce(f) ↔ scan(f): every result on the way |
|  | `rx.remove-append` | remove endWith(x) |
|  | `rx.remove-catch` | remove catchError(f) |
|  | `rx.remove-debounce` | remove debounceTime(t) |
|  | `rx.remove-default-if-empty` | remove defaultIfEmpty(x) |
|  | `rx.remove-delay` | remove delay(t) |
|  | `rx.remove-distinct` | remove distinct() and distinctUntilChanged() |
|  | `rx.remove-filter` | remove filter(p) |
|  | `rx.remove-finally` | remove finalize(f) |
|  | `rx.remove-repeat` | remove repeat(n) |
|  | `rx.remove-retry` | remove retry(n) |
|  | `rx.remove-share` | remove share() and shareReplay(): every subscriber starts the source again |
|  | `rx.remove-start-with` | remove startWith(x) |
|  | `rx.remove-take` | remove take(n) |
|  | `rx.remove-take-until` | remove takeUntil(other) and takeUntilDestroyed() |
|  | `rx.remove-tap` | remove tap(f) |
|  | `rx.remove-throttle` | remove throttleTime(t), auditTime(t) and sampleTime(t) |
|  | `rx.remove-timeout` | remove timeout(t) |
|  | `rx.replay-to-publish` | shareReplay() → share(): late subscribers miss the earlier values |
|  | `rx.skip-last-to-take-last`, `rx.take-last-to-skip-last` | skipLast(n) ↔ takeLast(n) |
|  | `rx.skip-to-take`, `rx.take-to-skip` | skip(n) ↔ take(n) |
|  | `rx.skip-until-to-take-until`, `rx.take-until-to-skip-until` | skipUntil(other) ↔ takeUntil(other) |
|  | `rx.skip-while-to-take-while`, `rx.take-while-to-skip-while` | skipWhile(p) ↔ takeWhile(p) |
| `statement` | `statement.call-removal` | remove a call statement |
|  | `statement.expression-removal` | remove an assignment or increment statement |
|  | `statement.jump-removal` | remove return;, throw, break or continue |
| `store.dispatch` | `store.dispatch.drop-unwrap` | dispatch(thunk()).unwrap() → dispatch(thunk()) |
| `store.effect` | `store.effect.ignore-action` | an effect does not react to an action: ofType(a, b) → ofType(b) |
|  | `store.effect.reject-to-fulfill` | a failed thunk succeeds: rejectWithValue(error) → error |
|  | `store.effect.skip` | a saga does not run an effect: yield put(action) → yield undefined |
| `store.entity` | `store.entity.other-operation` | an entity adapter adds instead of upserting or setting, or the other way round |
| `store.middleware` | `store.middleware.block-action` | middleware does not pass an action on: next(action) → undefined |
| `store.reducer` | `store.reducer.drop-case` | remove addCase, addMatcher or addDefaultCase, or an action of an on(...) |
|  | `store.reducer.drop-slice` | remove a reducer from combineReducers, configureStore or provideStore |
|  | `store.reducer.drop-state-spread` | \{ ...state, a: 1 \} → \{ a: 1 \} |
|  | `store.reducer.drop-update` | \{ ...state, a: 1, b: 2 \} → \{ ...state, b: 2 \} |
|  | `store.reducer.ignore-action` | a reducer returns the state it was given |
|  | `store.reducer.mutate-state` | \{ ...state, a: 1 \} → Object.assign(state, \{ a: 1 \}), which changes the old state |
| `store.selector` | `store.selector.no-memo` | a createSelector that builds an object or array builds a new one on every call |
| `string` | `string.empty-to-text` | "" → "mutate.net" |
|  | `string.template-to-empty` | \`text\` → \`\` |
|  | `string.to-empty` | "text" → "" |
| `unary` | `unary.bitwise-not-removal` | \~x → x |
|  | `unary.plus-to-minus` | +x → -x |
| `update` | `update.dec-to-inc`, `update.inc-to-dec` | -- ↔ ++ |
<!-- /mutators -->

## Rust

The [Common Mutators](#common-mutators), and these.

<!-- mutators:rust -->
| Kind | Id | Change |
| --- | --- | --- |
| `arith` | `arith.div-to-mod` | / → % |
|  | `arith.minus-to-div` | - → / |
|  | `arith.mod-to-plus` | % → + |
|  | `arith.mul-to-plus`, `arith.plus-to-mul` | \* ↔ + |
| `assign` | `assign.add-to-mul`, `assign.mul-to-add` | += ↔ \*= |
|  | `assign.add-to-sub`, `assign.sub-to-add` | += ↔ -= |
|  | `assign.and-to-or`, `assign.or-to-and` | &= ↔ \|= |
|  | `assign.and-to-xor`, `assign.xor-to-and` | &= ↔ ^= |
|  | `assign.div-to-mod`, `assign.mod-to-div` | /= ↔ %= |
|  | `assign.div-to-mul`, `assign.mul-to-div` | /= ↔ \*= |
|  | `assign.mod-to-add` | %= → += |
|  | `assign.or-to-xor`, `assign.xor-to-or` | \|= ↔ ^= |
|  | `assign.shl-to-shr`, `assign.shr-to-shl` | \<\<= ↔ \>\>= |
|  | `assign.sub-to-div` | -= → /= |
| `bit` | `bit.and-to-xor` | & → ^ |
|  | `bit.or-to-xor`, `bit.xor-to-or` | \| ↔ ^ |
| `bool` | `bool.false-to-true`, `bool.true-to-false` | false ↔ true |
| `fn` | `fn.body-to-value` | replace a function body with a value of its return type |
| `match` | `match.arm-removal` | remove a match arm when a wildcard arm follows |
|  | `match.guard-to-false` | match guard → false |
|  | `match.guard-to-true` | match guard → true |
| `rel` | `rel.gt-to-eq` | \> → == |
|  | `rel.gt-to-lt`, `rel.lt-to-gt` | \> ↔ \< |
|  | `rel.lt-to-eq` | \< → == |
| `rx` | `rx.drop-completed-handler` | on\_complete(f) does nothing (rxrust) |
|  | `rx.drop-error-handler` | on\_error(f) does nothing (rxrust) |
|  | `rx.error-to-completed` | observer.error(e) → observer.complete() (rxrust) |
|  | `rx.remove-debounce` | debounce(t) to a pause of zero (rxrust) |
|  | `rx.remove-delay` | delay(t) to a delay of zero (rxrust) |
|  | `rx.remove-filter` | filter(p) lets every value through |
|  | `rx.remove-finally` | finalize(f) does nothing (rxrust) |
|  | `rx.remove-retry` | retry(n) → retry(0) (rxrust) |
|  | `rx.remove-skip` | skip(n) → skip(0) |
|  | `rx.remove-start-with` | start\_with(vec!\[x\]) → start\_with(Vec::new()) (rxrust) |
|  | `rx.remove-take` | take(n) → take(usize::MAX) |
|  | `rx.remove-tap` | tap(f) and inspect(f) do nothing |
|  | `rx.remove-throttle` | throttle\_time(t) to a time of zero (rxrust) |
| `store.reducer` | `store.reducer.ignore-action` | a Yew or Yewdux reducer returns the state it was given |
<!-- /mutators -->

## Go

The [Common Mutators](#common-mutators), and these.

<!-- mutators:go -->
| Kind | Id | Change |
| --- | --- | --- |
| `assign` | `assign.add-to-sub`, `assign.sub-to-add` | += ↔ -= |
|  | `assign.and-not-to-and` | &^= → &= |
|  | `assign.and-to-or`, `assign.or-to-and` | &= ↔ \|= |
|  | `assign.div-to-mul`, `assign.mul-to-div` | /= ↔ \*= |
|  | `assign.mod-to-mul` | %= → \*= |
|  | `assign.shl-to-shr`, `assign.shr-to-shl` | \<\<= ↔ \>\>= |
|  | `assign.to-plain` | x += y → x = y (any compound assignment) |
|  | `assign.xor-to-and` | ^= → &= |
| `bit` | `bit.and-not-to-and` | &^ → & |
| `loop` | `loop.break-to-continue` | break → continue in a loop |
| `rel` | `rel.gt-to-le` | \> → \<= |
|  | `rel.lt-to-ge` | \< → \>= |
| `rx` | `rx.combine-latest-to-zip`, `rx.zip-to-combine-latest` | CombineLatest2(a, b) ↔ Zip2(a, b) (ro) |
|  | `rx.concat-to-merge`, `rx.merge-to-concat` | Concat(a, b) ↔ Merge(a, b) |
|  | `rx.first-to-last`, `rx.last-to-first` | First() ↔ Last() |
|  | `rx.max-to-min`, `rx.min-to-max` | Max() ↔ Min() |
|  | `rx.race-to-merge` | Amb(a, b) and Race(a, b) → Merge(a, b) |
|  | `rx.reduce-to-scan`, `rx.scan-to-reduce` | Reduce(f, seed) ↔ Scan(f, seed): every result on the way (ro) |
|  | `rx.remove-append` | remove EndWith(x) (ro) |
|  | `rx.remove-catch` | remove OnErrorReturn(f) and Catch(f) |
|  | `rx.remove-debounce` | remove Debounce(t) (RxGo) |
|  | `rx.remove-default-if-empty` | remove DefaultIfEmpty(x) |
|  | `rx.remove-delay` | remove Delay(t) (ro) |
|  | `rx.remove-distinct` | remove Distinct() and DistinctUntilChanged() |
|  | `rx.remove-filter` | remove Filter(p) |
|  | `rx.remove-finally` | remove TapOnFinalize(f) (ro) |
|  | `rx.remove-repeat` | remove Repeat(n) |
|  | `rx.remove-retry` | remove Retry(n) |
|  | `rx.remove-share` | remove Share(): every subscriber starts the source again (ro) |
|  | `rx.remove-start-with` | remove StartWith(x) |
|  | `rx.remove-take` | remove Take(n) |
|  | `rx.remove-take-until` | remove TakeUntil(other) |
|  | `rx.remove-tap` | remove Tap(f) (ro) |
|  | `rx.remove-throttle` | remove Sample(t) and ThrottleTime(t) |
|  | `rx.remove-timeout` | remove Timeout(t) (ro) |
|  | `rx.skip-last-to-take-last`, `rx.take-last-to-skip-last` | SkipLast(n) ↔ TakeLast(n) |
|  | `rx.skip-to-take`, `rx.take-to-skip` | Skip(n) ↔ Take(n) |
|  | `rx.skip-until-to-take-until`, `rx.take-until-to-skip-until` | SkipUntil(other) ↔ TakeUntil(other) (ro) |
|  | `rx.skip-while-to-take-while`, `rx.take-while-to-skip-while` | SkipWhile(p) ↔ TakeWhile(p) |
| `store.effect` | `store.effect.drop-command` | a returned tea.Cmd → nil |
| `store.reducer` | `store.reducer.ignore-action` | a case of a Bubble Tea Update returns the model it was given |
| `update` | `update.dec-to-inc`, `update.inc-to-dec` | x-- ↔ x++ |
<!-- /mutators -->

## Python

The [Common Mutators](#common-mutators), and these.

<!-- mutators:python -->
| Kind | Id | Change |
| --- | --- | --- |
| `arith` | `arith.floordiv-to-div` | // → / |
|  | `arith.pow-to-mul` | \*\* → \* |
| `assign` | `assign.add-to-sub`, `assign.sub-to-add` | += ↔ -= |
|  | `assign.and-to-or`, `assign.or-to-and` | &= ↔ \|= |
|  | `assign.div-to-mul`, `assign.mul-to-div` | /= ↔ \*= |
|  | `assign.floordiv-to-div` | //= → /= |
|  | `assign.mod-to-div` | %= → /= |
|  | `assign.pow-to-mul` | \*\*= → \*= |
|  | `assign.shl-to-shr`, `assign.shr-to-shl` | \<\<= ↔ \>\>= |
|  | `assign.to-plain` | a += b → a = b (any augmented assignment) |
|  | `assign.value-to-none` | a = b → a = None (a = None → a = "") |
|  | `assign.xor-to-and` | ^= → &= |
| `bool` | `bool.false-to-true`, `bool.true-to-false` | False ↔ True |
| `call` | `call.arg-removal` | remove a call argument |
|  | `call.arg-to-none` | a call argument → None |
|  | `call.dict-keyword` | dict(a=b) → dict(aXX=b) |
| `identity` | `identity.is-not-to-is`, `identity.is-to-is-not` | is not ↔ is |
| `lambda` | `lambda.body-to-none` | lambda: x → lambda: None |
| `loop` | `loop.break-to-continue`, `loop.continue-to-break` | break ↔ continue |
|  | `loop.break-to-return` | break → return |
| `match` | `match.case-removal` | remove a case of a match |
| `membership` | `membership.in-to-not-in`, `membership.not-in-to-in` | in ↔ not in |
| `method` | `method.find-to-rfind`, `method.rfind-to-find` | .find() ↔ .rfind() |
|  | `method.index-to-rindex`, `method.rindex-to-index` | .index() ↔ .rindex() |
|  | `method.ljust-to-rjust`, `method.rjust-to-ljust` | .ljust() ↔ .rjust() |
|  | `method.lower-to-upper`, `method.upper-to-lower` | .lower() ↔ .upper() |
|  | `method.lstrip-to-rstrip`, `method.rstrip-to-lstrip` | .lstrip() ↔ .rstrip() |
|  | `method.partition-to-rpartition`, `method.rpartition-to-partition` | .partition() ↔ .rpartition() |
|  | `method.removeprefix-to-removesuffix`, `method.removesuffix-to-removeprefix` | .removeprefix() ↔ .removesuffix() |
|  | `method.rsplit-to-split`, `method.split-to-rsplit` | .rsplit() ↔ .split() |
| `name` | `name.deepcopy-to-copy` | deepcopy → copy |
| `number` | `number.increment` | a number to that number plus one |
| `rel` | `rel.gt-to-le` | \> → \<= |
|  | `rel.lt-to-ge` | \< → \>= |
| `rx` | `rx.all-to-any`, `rx.any-to-all` | all(p) ↔ some(p) |
|  | `rx.combine-latest-to-zip`, `rx.zip-to-combine-latest` | combine\_latest(a, b) ↔ zip(a, b) |
|  | `rx.concat-to-merge` | concat(a, b) → merge(a, b), concat\_map(f) → flat\_map(f) |
|  | `rx.debounce-to-throttle`, `rx.throttle-to-debounce` | debounce(t) ↔ throttle\_first(t): send while values keep coming |
|  | `rx.error-to-completed` | observer.on\_error(e) → observer.on\_completed() |
|  | `rx.first-to-last`, `rx.last-to-first` | first() ↔ last() |
|  | `rx.max-to-min`, `rx.min-to-max` | max() ↔ min() |
|  | `rx.merge-to-concat` | merge(a, b) → concat(a, b), flat\_map(f) → concat\_map(f) |
|  | `rx.merge-to-switch`, `rx.switch-to-merge` | flat\_map(f) ↔ flat\_map\_latest(f): drop the older inner streams |
|  | `rx.race-to-merge` | amb(a, b) → merge(a, b) |
|  | `rx.reduce-to-scan`, `rx.scan-to-reduce` | reduce(f) ↔ scan(f): every result on the way |
|  | `rx.remove-catch` | remove catch(f) |
|  | `rx.remove-debounce` | remove debounce(t) |
|  | `rx.remove-default-if-empty` | remove default\_if\_empty(x) |
|  | `rx.remove-delay` | remove delay(t) |
|  | `rx.remove-distinct` | remove distinct() and distinct\_until\_changed() |
|  | `rx.remove-filter` | remove filter(p) |
|  | `rx.remove-finally` | remove finally\_action(f) |
|  | `rx.remove-repeat` | remove repeat(n) |
|  | `rx.remove-retry` | remove retry(n) |
|  | `rx.remove-share` | remove share(): every subscriber starts the source again |
|  | `rx.remove-start-with` | remove start\_with(x) |
|  | `rx.remove-take` | remove take(n) |
|  | `rx.remove-take-until` | remove take\_until(other) |
|  | `rx.remove-tap` | remove do\_action(f) |
|  | `rx.remove-throttle` | remove throttle\_first(t) and sample(t) |
|  | `rx.remove-timeout` | remove timeout(t) |
|  | `rx.replay-to-publish` | replay() → publish(): late subscribers miss the earlier values |
|  | `rx.skip-last-to-take-last`, `rx.take-last-to-skip-last` | skip\_last(n) ↔ take\_last(n) |
|  | `rx.skip-to-take`, `rx.take-to-skip` | skip(n) ↔ take(n) |
|  | `rx.skip-until-to-take-until`, `rx.take-until-to-skip-until` | skip\_until(other) ↔ take\_until(other) |
|  | `rx.skip-while-to-take-while`, `rx.take-while-to-skip-while` | skip\_while(p) ↔ take\_while(p) |
|  | `rx.with-latest-from-to-combine-latest` | with\_latest\_from(b) → combine\_latest(b) |
| `string` | `string.lower` | a string literal → lower case |
|  | `string.upper` | a string literal → upper case |
|  | `string.wrap` | "s" → "XXsXX" |
| `ternary` | `ternary.condition-to-false` | a if c else b → a if (c) and False else b |
|  | `ternary.condition-to-true` | a if c else b → a if (c) or True else b |
| `unary` | `unary.invert-removal` | \~x → x |
|  | `unary.plus-to-minus` | +x → -x |
<!-- /mutators -->

## Java

Java has `>>>` too, and the arithmetic of `BigDecimal` and `BigInteger`, which is in methods. Support for Java is
experimental ([java.md](java.md)).

<!-- mutators:java -->
| Kind | Id | Change |
| --- | --- | --- |
| `assign` | `assign.add-to-sub`, `assign.sub-to-add` | += ↔ -= |
|  | `assign.and-to-or`, `assign.or-to-and` | &= ↔ \|= |
|  | `assign.div-to-mul`, `assign.mul-to-div` | /= ↔ \*= |
|  | `assign.mod-to-mul` | %= → \*= |
|  | `assign.shl-to-shr`, `assign.shr-to-shl` | \<\<= ↔ \>\>= |
|  | `assign.to-plain` | x += y → x = y (any compound assignment) |
|  | `assign.ushr-to-shl` | \>\>\>= → \<\<= |
|  | `assign.xor-to-and` | ^= → &= |
| `bit` | `bit.ushr-to-shl` | \>\>\> → \<\< |
| `bool` | `bool.false-to-true`, `bool.true-to-false` | false ↔ true |
| `conditional` | `conditional.negate` | condition → !(condition), when it has no operator of its own to swap |
| `loop` | `loop.break-to-continue`, `loop.continue-to-break` | break ↔ continue in a loop |
| `method` | `method.add-to-subtract`, `method.subtract-to-add` | a.add(b) ↔ a.subtract(b) (BigDecimal, BigInteger) |
|  | `method.divide-to-multiply`, `method.multiply-to-divide` | a.divide(b) ↔ a.multiply(b) (BigDecimal, BigInteger) |
|  | `method.max-to-min`, `method.min-to-max` | max() ↔ min() |
| `rel` | `rel.gt-to-le` | \> → \<= |
|  | `rel.lt-to-ge` | \< → \>= |
| `return` | `return.to-empty` | return x → return an empty string, list, set, map, stream or Optional |
|  | `return.to-false` | return x → return false |
|  | `return.to-null` | return x → return null |
|  | `return.to-true` | return x → return true |
|  | `return.to-zero` | return x → return 0 |
| `rx` | `rx.all-to-any`, `rx.any-to-all` | all(p) ↔ any(p) |
|  | `rx.combine-latest-to-zip`, `rx.zip-to-combine-latest` | combineLatest(a, b, f) ↔ zip(a, b, f) |
|  | `rx.concat-to-merge` | concat(a, b) → merge(a, b), concatMap(f) → flatMap(f) |
|  | `rx.debounce-to-throttle`, `rx.throttle-to-debounce` | debounce(t, unit) ↔ throttleLast(t, unit): send while values keep coming (RxJava) |
|  | `rx.drop-completed-handler` | subscribe(next, error, complete) → subscribe(next, error) |
|  | `rx.drop-error-handler` | subscribe(next, error) → subscribe(next) |
|  | `rx.error-to-completed` | observer.onError(e) → observer.onComplete() |
|  | `rx.first-to-last` | first(x) → last(x), blockFirst() → blockLast() |
|  | `rx.last-to-first` | last(x) → first(x), blockLast() → blockFirst() |
|  | `rx.merge-to-concat` | merge(a, b) → concat(a, b), flatMap(f) → concatMap(f) |
|  | `rx.merge-to-switch`, `rx.switch-to-merge` | flatMap(f) ↔ switchMap(f): drop the older inner streams |
|  | `rx.race-to-merge` | ambWith(b) → mergeWith(b), Flux.firstWithSignal(a, b) → Flux.merge(a, b) |
|  | `rx.remove-append` | remove concatWith(b) |
|  | `rx.remove-catch` | remove onErrorReturn(f) and onErrorResume(f) |
|  | `rx.remove-debounce` | remove debounce(t) |
|  | `rx.remove-default-if-empty` | remove defaultIfEmpty(x) |
|  | `rx.remove-delay` | remove delay(t) and delayElements(t) |
|  | `rx.remove-distinct` | remove distinct() and distinctUntilChanged() |
|  | `rx.remove-filter` | remove filter(p) |
|  | `rx.remove-finally` | remove doFinally(f) |
|  | `rx.remove-repeat` | remove repeat(n) |
|  | `rx.remove-retry` | remove retry(n) |
|  | `rx.remove-share` | remove share(): every subscriber starts the source again |
|  | `rx.remove-start-with` | remove startWith(x) |
|  | `rx.remove-take` | remove take(n) |
|  | `rx.remove-take-until` | remove takeUntil(other) |
|  | `rx.remove-tap` | remove doOnNext(f), doOnError(f) and the like |
|  | `rx.remove-throttle` | remove throttleFirst(t), throttleLast(t) and sample(t) |
|  | `rx.remove-timeout` | remove timeout(t) |
|  | `rx.replay-to-publish` | replay() → publish(), cache() → share(): late subscribers miss the earlier values |
|  | `rx.skip-last-to-take-last`, `rx.take-last-to-skip-last` | skipLast(n) ↔ takeLast(n) |
|  | `rx.skip-to-take`, `rx.take-to-skip` | skip(n) ↔ take(n) |
|  | `rx.skip-until-to-take-until`, `rx.take-until-to-skip-until` | skipUntil(other) ↔ takeUntil(other) |
|  | `rx.skip-while-to-take-while`, `rx.take-while-to-skip-while` | skipWhile(p) ↔ takeWhile(p) |
| `statement` | `statement.call-removal` | remove a call statement |
| `unary` | `unary.bitwise-not-removal` | \~x → x |
| `update` | `update.dec-to-inc`, `update.inc-to-dec` | x-- ↔ x++ |
<!-- /mutators -->

### Java bytecode mutators

With [`--bytecode generated`](java.md#mutating-the-compiled-classes), code that the source mutants do not reach (Lombok's and other generated
code, Kotlin, Scala and Groovy) is mutated in the compiled classes. With `--bytecode all`, every class is mutated there instead of in source.

<!-- mutators:bytecode -->
| Kind | Id | Change |
| --- | --- | --- |
| `bytecode.arith` | `bytecode.arith.add-to-sub` | Compiled classes: a + b → a - b, x++ → x-- |
|  | `bytecode.arith.div-to-mul`, `bytecode.arith.mul-to-div` | Compiled classes: a / b ↔ a \* b |
|  | `bytecode.arith.rem-to-mul` | Compiled classes: a % b → a \* b |
|  | `bytecode.arith.sub-to-add` | Compiled classes: a - b → a + b, x-- → x++ |
| `bytecode.bitwise` | `bytecode.bitwise.and-to-or`, `bytecode.bitwise.or-to-and` | Compiled classes: a & b ↔ a \| b |
|  | `bytecode.bitwise.shl-to-shr`, `bytecode.bitwise.shr-to-shl` | Compiled classes: a \<\< b ↔ a \>\> b |
|  | `bytecode.bitwise.xor-to-and` | Compiled classes: a ^ b → a & b |
| `bytecode.boolean` | `bytecode.boolean.false-to-true`, `bytecode.boolean.true-to-false` | Compiled classes: false ↔ true |
| `bytecode.call` | `bytecode.call.remove-void` | Compiled classes: Removes the call of one of the project's methods that return nothing |
| `bytecode.compare` | `bytecode.compare.eq-to-ne`, `bytecode.compare.ne-to-eq` | Compiled classes: a == b ↔ a != b |
|  | `bytecode.compare.ge-to-gt`, `bytecode.compare.gt-to-ge` | Compiled classes: a \>= b ↔ a \> b |
|  | `bytecode.compare.ge-to-lt`, `bytecode.compare.lt-to-ge` | Compiled classes: a \>= b ↔ a \< b |
|  | `bytecode.compare.gt-to-le`, `bytecode.compare.le-to-gt` | Compiled classes: a \> b ↔ a \<= b |
|  | `bytecode.compare.le-to-lt`, `bytecode.compare.lt-to-le` | Compiled classes: a \<= b ↔ a \< b |
| `bytecode.condition` | `bytecode.condition.negate` | Compiled classes: Generated methods: a condition → its opposite |
| `bytecode.number` | `bytecode.number.increment` | Compiled classes: 10 → 11, -10 → -11 |
| `bytecode.string` | `bytecode.string.empty-to-text` | Compiled classes: "" → "mutate.net" |
|  | `bytecode.string.to-empty` | Compiled classes: "text" → "" |
| `bytecode.unary` | `bytecode.unary.negate-removal` | Compiled classes: -x → x |
<!-- /mutators -->

## C and C++

`--language c` and `--language cpp` list the same ids. In C, `return.to-empty` never applies, `method.*` swaps `fmin()` and
`fmax()`, and `return.to-null` returns a null pointer. Support for C and C++ is
experimental ([c-and-cpp.md](c-and-cpp.md)).

<!-- mutators:cpp -->
| Kind | Id | Change |
| --- | --- | --- |
| `assign` | `assign.add-to-sub`, `assign.sub-to-add` | += ↔ -= |
|  | `assign.and-to-or`, `assign.or-to-and` | &= ↔ \|= |
|  | `assign.div-to-mul`, `assign.mul-to-div` | /= ↔ \*= |
|  | `assign.mod-to-mul` | %= → \*= |
|  | `assign.shl-to-shr`, `assign.shr-to-shl` | \<\<= ↔ \>\>= |
|  | `assign.to-plain` | x += y → x = y (any compound assignment) |
|  | `assign.xor-to-and` | ^= → &= |
| `bool` | `bool.false-to-true`, `bool.true-to-false` | false ↔ true |
| `conditional` | `conditional.negate` | condition → !(condition), when it has no operator of its own to swap |
| `loop` | `loop.break-to-continue`, `loop.continue-to-break` | break ↔ continue in a loop |
| `method` | `method.max-to-min`, `method.min-to-max` | std::max() ↔ std::min() |
| `rel` | `rel.gt-to-le` | \> → \<= |
|  | `rel.lt-to-ge` | \< → \>= |
| `return` | `return.to-empty` | return x → return \{\}, for strings, containers and std::optional |
|  | `return.to-false` | return x → return false |
|  | `return.to-null` | return x → return nullptr |
|  | `return.to-true` | return x → return true |
|  | `return.to-zero` | return x → return 0 |
| `statement` | `statement.call-removal` | remove a call statement |
| `unary` | `unary.bitwise-not-removal` | \~x → x |
| `update` | `update.dec-to-inc`, `update.inc-to-dec` | x-- ↔ x++ |
<!-- /mutators -->

## PHP

Support for PHP is experimental ([php.md](php.md)).

<!-- mutators:php -->
| Kind | Id | Change |
| --- | --- | --- |
| `arith` | `arith.pow-to-div` | \*\* → / |
|  | `arith.pow-to-mul` | \*\* → \* |
| `array` | `array.arrow-to-greater` | \[a =\> b\] → \[a \> b\], when a or b is a property or a method call |
|  | `array.remove-first` | \[a, b\] → \[b\] |
|  | `array.spread-removal` | \[...x, y\] → \[x, y\] |
|  | `array.spread-to-first` | \[...x, y\] → \[\[...x\]\[0\], y\] |
|  | `array.spread-to-value` | \[...x\] → x |
| `assign` | `assign.add-to-sub`, `assign.sub-to-add` | += ↔ -= |
|  | `assign.and-to-or`, `assign.or-to-and` | &= ↔ \|= |
|  | `assign.div-to-mul`, `assign.mul-to-div` | /= ↔ \*= |
|  | `assign.mod-to-mul` | %= → \*= |
|  | `assign.pow-to-div` | \*\*= → /= |
|  | `assign.pow-to-mul` | \*\*= → \*= |
|  | `assign.shl-to-shr`, `assign.shr-to-shl` | \<\<= ↔ \>\>= |
|  | `assign.to-plain` | x += y → x = y (any compound assignment) |
|  | `assign.xor-to-and` | ^= → &= |
| `bool` | `bool.false-to-true`, `bool.true-to-false` | false ↔ true |
| `call` | `call.bcmath-to-operator` | bcadd(a, b) → (string) (a + b), and the same for the other bc functions |
|  | `call.mb-to-bytes` | mb\_strlen() → strlen(), and the same for the other mb\_ functions |
|  | `call.round-swap` | floor(), ceil() and round() → each other |
|  | `call.to-true` | array\_any() and array\_all() → true |
|  | `call.unwrap` | trim(x) → x, for functions that change their argument and return it |
| `cast` | `cast.removal` | (int) x → x (any cast) |
| `catch` | `catch.removal` | remove one of several catch blocks |
|  | `catch.type-removal` | catch (A \| B) → catch (B) and → catch (A) |
| `clone` | `clone.removal` | clone x → x |
| `coalesce` | `coalesce.swap` | a ?? b → b ?? a |
|  | `coalesce.to-default` | a ?? b → b |
|  | `coalesce.to-value` | a ?? b → a |
| `concat` | `concat.remove-left` | a . b → b |
|  | `concat.remove-right` | a . b → a |
|  | `concat.swap` | a . b → b . a |
| `conditional` | `conditional.negate` | condition → !(condition), when it has no operator of its own to swap |
|  | `conditional.swap-branches` | a ?: b to a ? b : a, and the same for a ? b : c when a has and, or, or xor |
| `eq` | `eq.eq-to-assign` | \$a == b → \$a = b |
| `finally` | `finally.removal` | remove a finally block that has a catch before it |
|  | `finally.unwrap` | try \{ a \} finally \{ b \} to a; b |
| `identity` | `identity.identical-to-not-identical`, `identity.not-identical-to-identical` | === ↔ !== |
| `instanceof` | `instanceof.negate` | x instanceof T → !(x instanceof T) |
|  | `instanceof.to-false` | x instanceof T → false, as an argument |
|  | `instanceof.to-true` | x instanceof T → true, as an argument |
| `logic` | `logic.negate` | a && b → !(a && b), and the same for \|\| |
|  | `logic.negate-all` | a && b → !a && !b, and the same for \|\| |
|  | `logic.negate-operand` | a && b → !a && b and to a && !b, and the same for \|\|, for operands that are a call, a variable or a constant |
|  | `logic.word-and-to-or` | and → or |
|  | `logic.word-or-to-and` | or → and |
| `loop` | `loop.break-to-continue`, `loop.continue-to-break` | break ↔ continue in a loop |
|  | `loop.condition-to-false` | the condition of a for, while or do → false |
|  | `loop.foreach-to-empty` | foreach over x → foreach over \[\] |
| `match` | `match.arm-removal` | remove an arm of a match, or one of the values of an arm |
| `method` | `method.max-to-min`, `method.min-to-max` | max() ↔ min() |
| `nullsafe` | `nullsafe.removal` | a?-\>b to a-\>b |
| `number` | `number.decrement` | an integer to that integer minus one |
|  | `number.increment` | an integer to that integer plus one |
|  | `number.negate` | return 5 → return -5 |
|  | `number.zero-one` | 0.0 → 1.0 and 1.0 → 0.0 |
| `regex` | `regex.no-matches` | preg\_match(a, b, \$m) → (int) (\$m = \[\]) |
|  | `regex.quote-removal` | preg\_quote(x) → x |
|  | `regex.remove-caret` | '/^a\$/' → '/a\$/' in preg\_match() |
|  | `regex.remove-dollar` | '/^a\$/' → '/^a/' in preg\_match() |
|  | `regex.remove-flag` | '/a/i' → '/a/' in preg\_match(), for each flag |
| `rel` | `rel.gt-to-le` | \> → \<= |
|  | `rel.lt-to-ge` | \< → \>= |
|  | `rel.spaceship-swap` | a \<=\> b → b \<=\> a |
| `return` | `return.removal` | remove a return statement |
|  | `return.to-empty` | return x → return '' or \[\] |
|  | `return.to-false` | return x → return false |
|  | `return.to-first-item` | return \$x → return only the first item of the array \$x |
|  | `return.to-null` | return x → return null |
|  | `return.to-true` | return x → return true |
|  | `return.to-zero` | return x → return 0 |
| `rx` | `rx.combine-latest-to-zip`, `rx.zip-to-combine-latest` | combineLatest(\[\$other\], f) ↔ zip(\[\$other\], f) |
|  | `rx.concat-to-merge` | concat(\$other) → merge(\$other), concatMap(f) → flatMap(f) |
|  | `rx.drop-completed-handler` | subscribe(next, error, complete) → subscribe(next, error) |
|  | `rx.drop-error-handler` | subscribe(next, error) → subscribe(next) |
|  | `rx.error-to-completed` | \$observer-\>onError(\$e) → \$observer-\>onCompleted() |
|  | `rx.merge-to-concat` | merge(\$other) → concat(\$other), flatMap(f) → concatMap(f) |
|  | `rx.merge-to-switch`, `rx.switch-to-merge` | flatMap(f) ↔ flatMapLatest(f): drop the older inner streams |
|  | `rx.reduce-to-scan`, `rx.scan-to-reduce` | reduce(f) ↔ scan(f): every result on the way |
|  | `rx.remove-catch` | remove catch(f) |
|  | `rx.remove-debounce` | remove debounce(t) |
|  | `rx.remove-default-if-empty` | remove defaultIfEmpty(x) |
|  | `rx.remove-delay` | remove delay(t) |
|  | `rx.remove-distinct` | remove distinct() and distinctUntilChanged() |
|  | `rx.remove-filter` | remove filter(p) |
|  | `rx.remove-finally` | remove finally(f) |
|  | `rx.remove-repeat` | remove repeat(n) |
|  | `rx.remove-retry` | remove retry(n) |
|  | `rx.remove-share` | remove share(): every subscriber starts the source again |
|  | `rx.remove-start-with` | remove startWith(x) |
|  | `rx.remove-take` | remove take(n) |
|  | `rx.remove-take-until` | remove takeUntil(other) |
|  | `rx.remove-tap` | remove do(f) |
|  | `rx.remove-throttle` | remove throttle(t) |
|  | `rx.remove-timeout` | remove timeout(t) |
|  | `rx.replay-to-publish` | shareReplay(n) → share(): late subscribers miss the earlier values |
|  | `rx.skip-last-to-take-last`, `rx.take-last-to-skip-last` | skipLast(n) ↔ takeLast(n) |
|  | `rx.skip-to-take`, `rx.take-to-skip` | skip(n) ↔ take(n) |
|  | `rx.skip-until-to-take-until`, `rx.take-until-to-skip-until` | skipUntil(\$other) ↔ takeUntil(\$other) |
|  | `rx.skip-while-to-take-while`, `rx.take-while-to-skip-while` | skipWhile(p) ↔ takeWhile(p) |
| `statement` | `statement.call-removal` | remove a call statement |
|  | `statement.throw-removal` | remove a throw statement |
| `switch` | `switch.shared-case-removal` | case 1: case 2: → case 2: and → case 1: |
| `throw` | `throw.to-value` | a ?? throw b to a ?? b (any throw that is part of an expression) |
| `unary` | `unary.bitwise-not-removal` | \~x → x |
| `update` | `update.dec-to-inc`, `update.inc-to-dec` | x-- ↔ x++ |
| `visibility` | `visibility.protected-to-private` | a protected method → private |
|  | `visibility.public-to-protected` | a public method → protected |
| `yield` | `yield.arrow-to-greater` | yield a =\> b → yield a \> b |
|  | `yield.remove-key` | yield a =\> b → yield b |
<!-- /mutators -->

## Assembly

For hand-written assembly: GNU assembler on x64 and Arm64, and NASM on x64. `asm.*` ids run along with those of C and C++ in a CMake project.
Support for assembly is experimental ([assembly.md](assembly.md)).

<!-- mutators:assembly -->
| Kind | Id | Change |
| --- | --- | --- |
| `asm` | `asm.add-to-sub` | Replace an addition with a subtraction (x64 add, Arm64 fadd, vectors too) |
|  | `asm.and-to-or` | Replace a bitwise and with an or |
|  | `asm.call-removal` | Remove a call |
|  | `asm.condition-boundary` | Move the boundary of a comparison (jl → jle) |
|  | `asm.condition-negate` | Turn the condition of a jump, a set or a conditional move around (jl → jge) |
|  | `asm.dec-to-inc` | Replace dec with inc |
|  | `asm.div-to-mul` | Replace a division with a multiplication |
|  | `asm.inc-to-dec` | Replace inc with dec |
|  | `asm.max-to-min` | Replace a maximum with a minimum |
|  | `asm.min-to-max` | Replace a minimum with a maximum |
|  | `asm.mul-to-add` | Replace an integer multiplication with an addition |
|  | `asm.mul-to-div` | Replace a floating-point multiplication with a division |
|  | `asm.neg-removal` | Remove a negation |
|  | `asm.not-removal` | Remove a bitwise not |
|  | `asm.number-increment` | Add 1 to a number that is loaded, multiplied by or added in an address calculation |
|  | `asm.or-to-and` | Replace a bitwise or with an and |
|  | `asm.rol-to-ror` | Replace a rotation to the left with one to the right |
|  | `asm.ror-to-rol` | Replace a rotation to the right with one to the left |
|  | `asm.sar-to-shr` | Replace an arithmetic shift to the right, which keeps the sign, with a logical one |
|  | `asm.shl-to-shr` | Replace a shift to the left with a logical shift to the right |
|  | `asm.shr-to-shl` | Replace a logical shift to the right with a shift to the left |
|  | `asm.sign-to-zero-extend` | Fill the upper bits with zeros instead of the sign (movsx → movzx) |
|  | `asm.store-removal` | Remove a store in memory, except to the stack |
|  | `asm.sub-to-add` | Replace a subtraction with an addition |
|  | `asm.xor-to-and` | Replace a bitwise exclusive or with an and |
|  | `asm.zero-to-sign-extend` | Fill the upper bits with the sign instead of zeros (movzx → movsx) |
<!-- /mutators -->

## WebAssembly

For compiled modules, with [`--wasm`](wasm.md). The change is shown as the operator in the source; what changes is the instruction it was
compiled to.

<!-- mutators:wasm -->
| Kind | Id | Change |
| --- | --- | --- |
| `wasm.arith` | `wasm.arith.add-to-sub` | a + compiled to an add or sub instruction: the other one |
|  | `wasm.arith.div-to-mul`, `wasm.arith.mul-to-div` | div ↔ mul |
|  | `wasm.arith.rem-to-mul` | rem → mul |
|  | `wasm.arith.sub-to-add` | a - compiled to an add or sub instruction: the other one |
| `wasm.bitwise` | `wasm.bitwise.and-to-or`, `wasm.bitwise.or-to-and` | and ↔ or |
|  | `wasm.bitwise.shl-to-shr`, `wasm.bitwise.shr-to-shl` | shl ↔ shr |
|  | `wasm.bitwise.xor-to-and` | xor → and |
| `wasm.boolean` | `wasm.boolean.false-to-true`, `wasm.boolean.true-to-false` | false ↔ true |
| `wasm.call` | `wasm.call.remove-void` | remove a call of a function in the project that returns nothing |
| `wasm.compare` | `wasm.compare.eq-to-ne`, `wasm.compare.ne-to-eq` | == ↔ != |
|  | `wasm.compare.ge-to-gt`, `wasm.compare.gt-to-ge` | \>= ↔ \> (the comparison's boundary) |
|  | `wasm.compare.ge-to-lt`, `wasm.compare.lt-to-ge` | \>= ↔ \< (the comparison negated) |
|  | `wasm.compare.gt-to-le`, `wasm.compare.le-to-gt` | \> ↔ \<= (the comparison negated) |
|  | `wasm.compare.le-to-lt`, `wasm.compare.lt-to-le` | \<= ↔ \< (the comparison's boundary) |
| `wasm.number` | `wasm.number.increment` | a number constant n → n + 1 |
| `wasm.unary` | `wasm.unary.negate-removal` | -x → x, for floating-point numbers |
|  | `wasm.unary.not-removal` | !x → x |
<!-- /mutators -->

## Machine code

For linked programs, with [`--native`](native.md). As for WebAssembly, the change is shown as the operator in the source. Every change
has to fit where the instruction was, so `*` on whole numbers becomes `+`, `%` has no mutant, and a number only grows where the
instruction has room for it.

<!-- mutators:native -->
| Kind | Id | Change |
| --- | --- | --- |
| `native.arith` | `native.arith.add-to-sub`, `native.arith.sub-to-add` | + ↔ - |
|  | `native.arith.div-to-mul`, `native.arith.mul-to-div` | / ↔ \* |
|  | `native.arith.mul-to-add` | \* → +, for whole numbers |
| `native.bitwise` | `native.bitwise.and-to-or`, `native.bitwise.or-to-and` | & ↔ \| |
|  | `native.bitwise.shl-to-shr`, `native.bitwise.shr-to-shl` | \<\< ↔ \>\> |
|  | `native.bitwise.xor-to-and` | ^ → & |
| `native.boolean` | `native.boolean.false-to-true`, `native.boolean.true-to-false` | false ↔ true |
| `native.call` | `native.call.remove-void` | remove a call of a function in the project that returns nothing |
| `native.compare` | `native.compare.eq-to-ne`, `native.compare.ne-to-eq` | == ↔ != |
|  | `native.compare.ge-to-gt`, `native.compare.gt-to-ge` | \>= ↔ \> (the comparison's boundary) |
|  | `native.compare.ge-to-lt`, `native.compare.lt-to-ge` | \>= ↔ \< (the comparison negated) |
|  | `native.compare.gt-to-le`, `native.compare.le-to-gt` | \> ↔ \<= (the comparison negated) |
|  | `native.compare.le-to-lt`, `native.compare.lt-to-le` | \<= ↔ \< (the comparison's boundary) |
| `native.number` | `native.number.increment` | a whole number constant n → n + 1 |
| `native.unary` | `native.unary.negate-removal` | -x → x, for whole numbers |
|  | `native.unary.not-removal` | !x → x |
<!-- /mutators -->

## LLVM IR

For C, C++ and Rust, with [`--llvm`](llvm.md): the mutants are placed while the project's own build compiles it. As for WebAssembly, the
change is shown as the operator in the source.

<!-- mutators:llvm -->
| Kind | Id | Change |
| --- | --- | --- |
| `llvm.arith` | `llvm.arith.add-to-sub`, `llvm.arith.sub-to-add` | + ↔ - |
|  | `llvm.arith.div-to-mul`, `llvm.arith.mul-to-div` | / ↔ \* |
|  | `llvm.arith.rem-to-mul` | % → \* |
| `llvm.bitwise` | `llvm.bitwise.and-to-or`, `llvm.bitwise.or-to-and` | & ↔ \| |
|  | `llvm.bitwise.shl-to-shr`, `llvm.bitwise.shr-to-shl` | \<\< ↔ \>\> |
|  | `llvm.bitwise.xor-to-and` | ^ → & |
| `llvm.boolean` | `llvm.boolean.false-to-true`, `llvm.boolean.true-to-false` | false ↔ true |
| `llvm.call` | `llvm.call.remove-void` | remove a call of a function in the project that returns nothing |
| `llvm.compare` | `llvm.compare.eq-to-ne`, `llvm.compare.ne-to-eq` | == ↔ != |
|  | `llvm.compare.ge-to-gt`, `llvm.compare.gt-to-ge` | \>= ↔ \> (the comparison's boundary) |
|  | `llvm.compare.ge-to-lt`, `llvm.compare.lt-to-ge` | \>= ↔ \< (the comparison negated) |
|  | `llvm.compare.gt-to-le`, `llvm.compare.le-to-gt` | \> ↔ \<= (the comparison negated) |
|  | `llvm.compare.le-to-lt`, `llvm.compare.lt-to-le` | \<= ↔ \< (the comparison's boundary) |
| `llvm.number` | `llvm.number.increment` | a number constant n → n + 1 |
| `llvm.unary` | `llvm.unary.negate-removal` | -x → x |
|  | `llvm.unary.not-removal` | !x → x |
<!-- /mutators -->

## Keeping this page right

The tables between the `<!-- mutators:... -->` markers are written from the code by `MutatorDocumentTests`, which fails
when they differ. After adding or changing a mutator:

```sh
MUTATE_UPDATE_DOCS=1 dotnet run --project tests/Mutate.CSharp.Tests -- -class MutateNet.CSharp.Tests.MutatorDocumentTests
```
