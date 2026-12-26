using Microsoft.CodeAnalysis.CSharp;
using MutateNet.Core;

namespace MutateNet.CSharp.Tests;

/// <summary>Every mutator and equivalent-mutant filter as list-mutators, the reports and the documentation show it.</summary>
public sealed class MutatorCatalogListTests
{
    private static void Check(IEnumerable<MutatorDescriptor> descriptors, string expected)
    {
        IEnumerable<string> lines = descriptors.Select(d => $"{d.Id} ({d.Group}, {d.Profile}{(d.NeedsTestLibrary ? ", by tests" : "")}): {d.Description}");

        Assert.Equal(expected.ReplaceLineEndings("\n"), string.Join('\n', lines));
    }

    [Fact]
    public void A_mutator_is_found_by_the_kinds_it_mutates()
    {
        var condition = new MutateNet.CSharp.Mutators.ConditionMutator();
        var pattern = new MutateNet.CSharp.Mutators.PatternMutator();
        var catalog = new MutateNet.CSharp.Mutators.MutatorCatalog([pattern, condition]);

        Assert.Equal([condition], catalog.For(SyntaxKind.IfStatement));
        Assert.Equal([pattern], catalog.For(SyntaxKind.IsPatternExpression));
        Assert.Empty(catalog.For(SyntaxKind.Block)); // between the kinds of the two
        Assert.Empty(catalog.For((SyntaxKind)ushort.MaxValue));
        Assert.Equal(catalog.Descriptors.Select(d => d.Id).Order(StringComparer.Ordinal), catalog.Descriptors.Select(d => d.Id));
    }

    [Fact]
    public void Mutators() => Check(MutationEngine.Mutators, """
        argument.remove-optional (argument, Strong): drop an argument to an optional parameter: M(a, b) → M(a)
        arith.div-to-mul (arithmetic, Default): / → *
        arith.minus-to-plus (arithmetic, Default): - → +
        arith.mod-to-mul (arithmetic, Default): % → *
        arith.mul-to-div (arithmetic, Default): * → /
        arith.plus-to-minus (arithmetic, Default): + → -
        assign.add-to-sub (assignment, Default): += → -=
        assign.and-to-or (assignment, Default): &= → |=
        assign.and-to-xor (assignment, Default): &= → ^=
        assign.coalesce-to-plain (assignment, Default): ??= → =
        assign.div-to-mul (assignment, Default): /= → *=
        assign.mod-to-mul (assignment, Default): %= → *=
        assign.mul-to-div (assignment, Default): *= → /=
        assign.or-to-and (assignment, Default): |= → &=
        assign.or-to-xor (assignment, Default): |= → ^=
        assign.shl-to-shr (assignment, Default): <<= → >>=
        assign.shl-to-ushr (assignment, Default): <<= → >>>=
        assign.shr-to-shl (assignment, Default): >>= → <<=
        assign.shr-to-ushr (assignment, Default): >>= → >>>=
        assign.sub-to-add (assignment, Default): -= → +=
        assign.ushr-to-shl (assignment, Default): >>>= → <<=
        assign.ushr-to-shr (assignment, Default): >>>= → >>=
        assign.xor-to-and (assignment, Default): ^= → &=
        assign.xor-to-or (assignment, Default): ^= → |=
        async.configure-await-capture (async, Default): ConfigureAwait(false) → resume on the caller's context (always, when a context is captured)
        async.configure-await-release (async, Default): ConfigureAwait(true) → resume off the caller's context (always on the thread pool when a context is captured)
        async.whenall-to-whenany (async, Default): Task.WhenAll() → Task.WhenAny()
        async.whenany-to-whenall (async, Default): Task.WhenAny() → Task.WhenAll()
        bit.and-to-or (bitwise, Default): & → |
        bit.or-to-and (bitwise, Default): | → &
        bit.shl-to-shr (bitwise, Default): << → >>
        bit.shl-to-ushr (bitwise, Default): << → >>>
        bit.shr-to-shl (bitwise, Default): >> → <<
        bit.shr-to-ushr (bitwise, Default): >> → >>>
        bit.ushr-to-shl (bitwise, Default): >>> → <<
        bit.ushr-to-shr (bitwise, Default): >>> → >>
        bit.xor-to-and (bitwise, Default): ^ → &
        bit.xor-to-not (bitwise, Default): a ^ b → ~(a ^ b)
        blazor.bind-one-way (blazor, Default): @bind keeps showing the value but no longer writes it back
        blazor.remove-attribute (blazor, Default): remove an attribute whose value is C#, or @attributes
        blazor.remove-child-content (blazor, Default): do not pass child content (a RenderFragment) to a component
        blazor.remove-event-handler (blazor, Default): remove an event handler: @onclick="Save"
        blazor.remove-event-modifier (blazor, Default): remove @onclick:preventDefault or @onclick:stopPropagation
        blazor.remove-key (blazor, Strong): remove @key
        blazor.remove-markup (blazor, Strong): remove static text or elements
        blazor.remove-output (blazor, Default): do not render @expression
        blazor.remove-parameter (blazor, Default): do not pass a parameter to a component, so its default applies
        blazor.remove-ref (blazor, Default): do not set the @ref field
        blazor.remove-render-mode (blazor, Strong): remove @rendermode
        blazor.remove-static-attribute (blazor, Strong): remove a plain HTML attribute: class="total"
        blazor.should-render-false (blazor, Default): ShouldRender returns false
        blazor.should-render-true (blazor, Default): ShouldRender returns true
        blazor.skip-bind-after (blazor, Default): do not call the @bind:after callback
        blazor.skip-callback (blazor, Default): do not raise an EventCallback: Changed.InvokeAsync(x) → Task.CompletedTask
        blazor.skip-state-has-changed (blazor, Default): InvokeAsync(StateHasChanged) → InvokeAsync(() => { })
        block.remove (block, Default): { body } → { } (or return default)
        bool.false-to-true (boolean, Default): false → true
        bool.true-to-false (boolean, Default): true → false
        checked.remove (checked, Default): checked(x) → x
        comparison.culture-swap (comparison, Strong): StringComparison.CurrentCulture ↔ InvariantCulture (with or without IgnoreCase)
        comparison.ignore-case (comparison, Strong): StringComparison.Ordinal → OrdinalIgnoreCase (and every case-sensitive comparison)
        comparison.match-case (comparison, Strong): StringComparison.OrdinalIgnoreCase → Ordinal (and every case-insensitive comparison)
        conditional.negate (conditional, Default): condition → !(condition)
        conditional.to-false (conditional, Default): condition → false
        conditional.to-true (conditional, Default): condition → true
        constant.increment (constant, All): n → n + 1
        constant.negate (constant, All): n → -n
        constant.to-zero (constant, Strong): n → 0
        constant.zero-to-one (constant, Strong): 0 → 1
        culture.current-to-invariant (culture, Strong): CultureInfo.CurrentCulture → CultureInfo.InvariantCulture
        culture.invariant-to-current (culture, Strong): CultureInfo.InvariantCulture → CultureInfo.CurrentCulture
        culture.remove-provider (culture, Strong): drop an IFormatProvider argument: x.ToString(c) → x.ToString()
        eq.eq-to-ge (equality, Strong): == → >=
        eq.eq-to-gt (equality, Strong): == → >
        eq.eq-to-le (equality, Strong): == → <=
        eq.eq-to-lt (equality, Strong): == → <
        eq.eq-to-ne (equality, Default): == → !=
        eq.ne-to-eq (equality, Default): != → ==
        eq.ne-to-ge (equality, Strong): != → >=
        eq.ne-to-gt (equality, Strong): != → >
        eq.ne-to-le (equality, Strong): != → <=
        eq.ne-to-lt (equality, Strong): != → <
        exception.to-base (exception, Strong): throw new XException(m) → throw new Exception(m)
        initializer.array-to-empty (initializer, Default): new T[] { 1, 2 } → new T[] { }
        initializer.collection-expression-to-empty (initializer, Default): [1, 2] → []
        initializer.collection-to-empty (initializer, Default): new T { 1, 2 } → new T { }
        initializer.empty-collection-expression-to-default (initializer, Default): [] → [default]
        initializer.object-to-empty (initializer, Default): new T { A = 1 } → new T { }
        linq.all-to-any (linq, Default): All() → Any()
        linq.any-to-all (linq, Default): Any() → All()
        linq.append-to-prepend (linq, Default): Append() → Prepend()
        linq.average-to-min (linq, Default): Average() → Min()
        linq.concat-to-except (linq, Default): Concat() → Except()
        linq.count-to-sum (linq, Default): Count() → Sum()
        linq.elementat-to-elementatordefault (linq, Default): ElementAt() → ElementAtOrDefault()
        linq.elementatordefault-to-elementat (linq, Default): ElementAtOrDefault() → ElementAt()
        linq.except-to-concat (linq, Default): Except() → Concat()
        linq.first-to-firstordefault (linq, Default): First() → FirstOrDefault()
        linq.first-to-last (linq, Default): First() → Last()
        linq.firstordefault-to-first (linq, Default): FirstOrDefault() → First()
        linq.firstordefault-to-lastordefault (linq, Default): FirstOrDefault() → LastOrDefault()
        linq.intersect-to-union (linq, Default): Intersect() → Union()
        linq.intersectby-to-unionby (linq, Default): IntersectBy() → UnionBy()
        linq.last-to-first (linq, Default): Last() → First()
        linq.last-to-lastordefault (linq, Default): Last() → LastOrDefault()
        linq.lastordefault-to-firstordefault (linq, Default): LastOrDefault() → FirstOrDefault()
        linq.lastordefault-to-last (linq, Default): LastOrDefault() → Last()
        linq.max-to-min (linq, Default): Max() → Min()
        linq.maxby-to-minby (linq, Default): MaxBy() → MinBy()
        linq.min-to-max (linq, Default): Min() → Max()
        linq.minby-to-maxby (linq, Default): MinBy() → MaxBy()
        linq.order-to-orderdescending (linq, Default): Order() → OrderDescending()
        linq.orderby-to-orderbydescending (linq, Default): OrderBy() → OrderByDescending()
        linq.orderbydescending-to-orderby (linq, Default): OrderByDescending() → OrderBy()
        linq.orderdescending-to-order (linq, Default): OrderDescending() → Order()
        linq.prepend-to-append (linq, Default): Prepend() → Append()
        linq.remove-distinct (linq, Default): remove Distinct()
        linq.remove-reverse (linq, Default): remove Reverse()
        linq.single-to-singleordefault (linq, Default): Single() → SingleOrDefault()
        linq.singleordefault-to-single (linq, Default): SingleOrDefault() → Single()
        linq.skip-to-take (linq, Default): Skip() → Take()
        linq.skiplast-to-takelast (linq, Default): SkipLast() → TakeLast()
        linq.skipwhile-to-takewhile (linq, Default): SkipWhile() → TakeWhile()
        linq.sum-to-max (linq, Default): Sum() → Max()
        linq.take-to-skip (linq, Default): Take() → Skip()
        linq.takelast-to-skiplast (linq, Default): TakeLast() → SkipLast()
        linq.takewhile-to-skipwhile (linq, Default): TakeWhile() → SkipWhile()
        linq.thenby-to-thenbydescending (linq, Default): ThenBy() → ThenByDescending()
        linq.thenbydescending-to-thenby (linq, Default): ThenByDescending() → ThenBy()
        linq.union-to-intersect (linq, Default): Union() → Intersect()
        linq.unionby-to-intersectby (linq, Default): UnionBy() → IntersectBy()
        logic.and-to-or (logical, Default): && → ||
        logic.or-to-and (logical, Default): || → &&
        logic.remove-not (logical, Default): !x → x
        logic.xor-to-eq (logical, Default): ^ → ==
        math.acos-to-acosh (math, Default): Acos() → Acosh()
        math.acos-to-asin (math, Default): Acos() → Asin()
        math.acos-to-atan (math, Default): Acos() → Atan()
        math.acosh-to-acos (math, Default): Acosh() → Acos()
        math.acosh-to-asinh (math, Default): Acosh() → Asinh()
        math.acosh-to-atanh (math, Default): Acosh() → Atanh()
        math.asin-to-acos (math, Default): Asin() → Acos()
        math.asin-to-asinh (math, Default): Asin() → Asinh()
        math.asin-to-atan (math, Default): Asin() → Atan()
        math.asinh-to-acosh (math, Default): Asinh() → Acosh()
        math.asinh-to-asin (math, Default): Asinh() → Asin()
        math.asinh-to-atanh (math, Default): Asinh() → Atanh()
        math.atan-to-acos (math, Default): Atan() → Acos()
        math.atan-to-asin (math, Default): Atan() → Asin()
        math.atan-to-atanh (math, Default): Atan() → Atanh()
        math.atanh-to-acosh (math, Default): Atanh() → Acosh()
        math.atanh-to-asinh (math, Default): Atanh() → Asinh()
        math.atanh-to-atan (math, Default): Atanh() → Atan()
        math.bitdecrement-to-bitincrement (math, Default): BitDecrement() → BitIncrement()
        math.bitincrement-to-bitdecrement (math, Default): BitIncrement() → BitDecrement()
        math.ceiling-to-floor (math, Default): Ceiling() → Floor()
        math.cos-to-cosh (math, Default): Cos() → Cosh()
        math.cos-to-sin (math, Default): Cos() → Sin()
        math.cos-to-tan (math, Default): Cos() → Tan()
        math.cosh-to-cos (math, Default): Cosh() → Cos()
        math.cosh-to-sinh (math, Default): Cosh() → Sinh()
        math.cosh-to-tanh (math, Default): Cosh() → Tanh()
        math.exp-to-log (math, Default): Exp() → Log()
        math.floor-to-ceiling (math, Default): Floor() → Ceiling()
        math.log-to-exp (math, Default): Log() → Exp()
        math.log-to-pow (math, Default): Log() → Pow()
        math.max-to-min (math, Default): Max() → Min()
        math.maxmagnitude-to-minmagnitude (math, Default): MaxMagnitude() → MinMagnitude()
        math.min-to-max (math, Default): Min() → Max()
        math.minmagnitude-to-maxmagnitude (math, Default): MinMagnitude() → MaxMagnitude()
        math.pow-to-log (math, Default): Pow() → Log()
        math.reciprocalestimate-to-reciprocalsqrtestimate (math, Default): ReciprocalEstimate() → ReciprocalSqrtEstimate()
        math.reciprocalsqrtestimate-to-reciprocalestimate (math, Default): ReciprocalSqrtEstimate() → ReciprocalEstimate()
        math.reciprocalsqrtestimate-to-sqrt (math, Default): ReciprocalSqrtEstimate() → Sqrt()
        math.sin-to-cos (math, Default): Sin() → Cos()
        math.sin-to-sinh (math, Default): Sin() → Sinh()
        math.sin-to-tan (math, Default): Sin() → Tan()
        math.sinh-to-cosh (math, Default): Sinh() → Cosh()
        math.sinh-to-sin (math, Default): Sinh() → Sin()
        math.sinh-to-tanh (math, Default): Sinh() → Tanh()
        math.tan-to-cos (math, Default): Tan() → Cos()
        math.tan-to-sin (math, Default): Tan() → Sin()
        math.tan-to-tanh (math, Default): Tan() → Tanh()
        math.tanh-to-cosh (math, Default): Tanh() → Cosh()
        math.tanh-to-sinh (math, Default): Tanh() → Sinh()
        math.tanh-to-tan (math, Default): Tanh() → Tan()
        null.coalesce-left (null, Default): a ?? b → a
        null.coalesce-right (null, Default): a ?? b → b
        null.coalesce-swap (null, Default): a ?? b → b ?? a
        parallel.first-item-only (parallel, Default): Parallel.ForEach and Parallel.ForEachAsync handle only the first item
        parallel.ignore-failures (parallel, Default): the exceptions of Parallel.ForEachAsync are lost
        parallel.one-at-a-time (parallel, Strong): Parallel.ForEach and Parallel.ForEachAsync run one item at a time
        pattern.and-to-or (pattern, Default): P and Q → P or Q
        pattern.ge-to-gt (pattern, Default): is >= x → is > x
        pattern.ge-to-lt (pattern, Default): is >= x → is < x
        pattern.gt-to-ge (pattern, Default): is > x → is >= x
        pattern.gt-to-le (pattern, Default): is > x → is <= x
        pattern.le-to-gt (pattern, Default): is <= x → is > x
        pattern.le-to-lt (pattern, Default): is <= x → is < x
        pattern.lt-to-ge (pattern, Default): is < x → is >= x
        pattern.lt-to-le (pattern, Default): is < x → is <= x
        pattern.negate (pattern, Default): x is P → x is not P
        pattern.or-to-and (pattern, Default): P or Q → P and Q
        pattern.remove-not (pattern, Default): x is not P → x is P
        playwright.api.drop-filter (playwright, Default): locator.Filter(...), locator.And(x) and locator.Or(x) → locator
        playwright.api.negate-assertion (playwright, Default): Expect(x).ToBeVisibleAsync() ↔ Expect(x).Not.ToBeVisibleAsync()
        playwright.api.opposite-action (playwright, Default): CheckAsync() ↔ UncheckAsync()
        playwright.api.opposite-state (playwright, Default): IsVisibleAsync() ↔ IsHiddenAsync(), IsEnabledAsync() ↔ IsDisabledAsync()
        playwright.api.other-element (playwright, Default): locator.First ↔ locator.Last
        playwright.api.skip-action (playwright, Default): do not do an action that is returned or passed on: button.ClickAsync() → Task.CompletedTask
        playwright.page.break-link (playwright, Default, by tests): a link leads nowhere: href="/functions"
        playwright.page.change-label (playwright, Default, by tests): change an attribute that names an element: aria-label, role, data-testid, placeholder, alt, title, for
        playwright.page.disable-control (playwright, Default, by tests): a button or input is disabled
        playwright.page.hide-element (playwright, Default, by tests): an element is in the page but not visible
        playwright.page.lose-role (playwright, Default, by tests): a button or heading only looks like one: <button> → <span>, <h1> → <div>
        playwright.server.allow-anonymous (playwright, Default, by tests): endpoint.RequireAuthorization() → endpoint
        playwright.server.fail-response (playwright, Default, by tests): a successful answer becomes status 500: Results.Ok(x), View(), Page()
        playwright.server.hide-error (playwright, Default, by tests): an error answer becomes an empty 200: Results.NotFound(), BadRequest(), Forbid()
        playwright.server.redirect-home (playwright, Default, by tests): NavigateTo(target) → NavigateTo("/"), Redirect(target) → Redirect("/")
        property.algebra.reverse-compare (property, Default, by tests): a.CompareTo(b) → b.CompareTo(a)
        property.algebra.swap-arguments (property, Default, by tests): f(a, b) → f(b, a), for two arguments of one type
        property.algebra.swap-operands (property, Default, by tests): a - b → b - a (also /, % and string +)
        property.equality.identity-hash (property, Default, by tests): GetHashCode returns the object's identity hash: equal values get different hash codes
        property.equality.ignore-member (property, Default, by tests): Equals ignores one of the members it compares: a && b → a && true
        property.equality.reference-equals (property, Default, by tests): Equals compares references instead of values
        property.metamorphic.swap-statements (property, Default, by tests): swap two neighbouring statements that use the same state
        property.parallel.check-then-act (property, Default, by tests): ConcurrentDictionary GetOrAdd, AddOrUpdate and TryAdd → a lookup, then a write
        property.parallel.interlocked-to-plain (property, Default, by tests): Interlocked.Increment(ref x) and the like → a plain read, then a write
        property.parallel.remove-lock (property, Default, by tests): lock (x) { ... } → { ... }, for a section that changes something (fails when two threads are inside)
        property.performance.slow-down (property, Default, by tests): a method with a loop takes ten times as long
        property.regression.midpoint-rounding (property, Default, by tests): MidpointRounding.ToEven ↔ AwayFromZero
        property.regression.remove-rounding (property, Default, by tests): Math.Round(x, n) → x
        property.regression.single-precision (property, Default, by tests): return a double → return it rounded to a float
        property.specification.wrong-state (property, Default, by tests): State.A → State.B where a state is assigned, returned or passed on
        property.stateful.keep-first-value (property, Default, by tests): d[key] = value → d.TryAdd(key, value): a second write to a key is lost
        property.stateful.other-end (property, Default, by tests): add or remove at the other end of a list: Add(x) ↔ Insert(0, x), RemoveAt(0) → RemoveAt(Count - 1), AddFirst ↔ AddLast
        razorpages.encode-raw (razorpages, Default): @Html.Raw(x) → @x, which encodes the HTML in x
        razorpages.page-instead-of-error (razorpages, Default): NotFound(), Forbid(), BadRequest() → Page()
        razorpages.redirect-instead-of-page (razorpages, Default): Page() → RedirectToPage(): the form's values and errors are lost
        razorpages.remove-attribute (razorpages, Default): remove an HTML attribute whose value has C# in it
        razorpages.remove-output (razorpages, Default): do not render @expression
        razorpages.remove-partial (razorpages, Default): do not render a partial view or a view component
        razorpages.remove-route-values (razorpages, Default): RedirectToPage("Edit", new { id }) → RedirectToPage("Edit")
        razorpages.remove-section (razorpages, Default): do not define @section Name { ... }
        razorpages.remove-static-attribute (razorpages, Strong): remove a plain HTML attribute: class="total"
        razorpages.remove-tag-helper-attribute (razorpages, Default): do not pass an attribute to a tag helper: asp-route-id="@Model.Id"
        razorpages.remove-text (razorpages, Strong): remove static text
        razorpages.skip-encoding (razorpages, Strong): @text → @Html.Raw(text), which lets HTML in the text through
        razorpages.skip-redirect (razorpages, Default): RedirectToPage("Index") → Page(): no redirect after a post
        razorpages.skip-tag-helper (razorpages, Default): render an element without its tag helper: <input asp-for="Name"> → <input>
        reactiveui.bind-to-one-way (reactiveui, Default): this.Bind(...) → this.OneWayBind(...): the view model does not get what the user types
        reactiveui.drop-can-execute (reactiveui, Default): ReactiveCommand.Create(run, canExecute) → ReactiveCommand.Create(run)
        reactiveui.negate-can-execute (reactiveui, Default): ReactiveCommand.Create(run, canExecute) → ReactiveCommand.Create(run, !canExecute)
        reactiveui.no-initial-value (reactiveui, Default): WhenAnyValue(...) → WhenAnyValue(...).Skip(1): the current value is not sent
        reactiveui.only-initial-value (reactiveui, Default): WhenAnyValue(...) → WhenAnyValue(...).Take(1): later changes are not sent
        reactiveui.remove-suppress (reactiveui, Default): SuppressChangeNotifications() and DelayChangeNotifications() → nothing is held back
        reactiveui.skip-notification (reactiveui, Default): this.RaiseAndSetIfChanged(ref f, v) → f = v: PropertyChanged is not raised
        regex.anchor-removal (regex, Default): remove an anchor (^, $, \b, ...)
        regex.class-child-removal (regex, Default): remove one member of a character class ([abc] → [bc])
        regex.class-negation (regex, Default): [abc] ↔ [^abc]
        regex.class-range (regex, Default): narrow or widen a range ([a-z] → [b-z])
        regex.class-to-any (regex, Default): [abc] → [\w\W]
        regex.group-to-noncapturing (regex, Default): (a) → (?:a)
        regex.lookaround-negation (regex, Default): (?=a) ↔ (?!a), (?<=a) ↔ (?<!a)
        regex.quantifier-quantity (regex, Default): change a quantifier's bounds (a{1,3} → a{2,3}, a+ → a{2,})
        regex.quantifier-removal (regex, Default): remove a quantifier (a+ → a)
        regex.quantifier-to-lazy (regex, Default): greedy quantifier → lazy (a+ → a+?)
        regex.shorthand-negation (regex, Default): \d ↔ \D, \w ↔ \W, \s ↔ \S
        regex.shorthand-nullification (regex, Default): \d → d
        regex.shorthand-to-any (regex, Default): \d → [\d\D]
        regex.unicode-negation (regex, Default): \p{L} ↔ \P{L}
        rel.ge-to-eq (relational, Strong): >= → ==
        rel.ge-to-gt (relational, Default): >= → >
        rel.ge-to-le (relational, Strong): >= → <=
        rel.ge-to-lt (relational, Default): >= → <
        rel.ge-to-ne (relational, Strong): >= → !=
        rel.gt-to-eq (relational, Strong): > → ==
        rel.gt-to-ge (relational, Default): > → >=
        rel.gt-to-le (relational, Default): > → <=
        rel.gt-to-lt (relational, Strong): > → <
        rel.gt-to-ne (relational, Strong): > → !=
        rel.le-to-eq (relational, Strong): <= → ==
        rel.le-to-ge (relational, Strong): <= → >=
        rel.le-to-gt (relational, Default): <= → >
        rel.le-to-lt (relational, Default): <= → <
        rel.le-to-ne (relational, Strong): <= → !=
        rel.lt-to-eq (relational, Strong): < → ==
        rel.lt-to-ge (relational, Default): < → >=
        rel.lt-to-gt (relational, Strong): < → >
        rel.lt-to-le (relational, Default): < → <=
        rel.lt-to-ne (relational, Strong): < → !=
        return.default (return, Strong): return x → return default(T) (0, false, null)
        return.empty-collection (return, Strong): return xs → return an empty array or collection
        return.empty-string (return, Strong): return s → return ""
        rx.all-to-any (rx, Default): All(p) → Any(p)
        rx.any-to-all (rx, Default): Any(p) → All(p)
        rx.combine-latest-to-zip (rx, Default): CombineLatest(a, b) → Zip(a, b)
        rx.concat-to-merge (rx, Default): Concat(a, b) → Merge(a, b)
        rx.debounce-to-throttle (rx, Default): Throttle(t) → Sample(t): send while values keep coming
        rx.drop-completed-handler (rx, Default): Subscribe(onNext, onCompleted) → Subscribe(onNext)
        rx.drop-error-handler (rx, Default): Subscribe(onNext, onError) → Subscribe(onNext)
        rx.error-to-completed (rx, Default): OnError(e) → OnCompleted()
        rx.first-to-last (rx, Default): FirstAsync() → LastAsync()
        rx.last-to-first (rx, Default): LastAsync() → FirstAsync()
        rx.leak-subscription (rx, Default): subscription.DisposeWith(d) → subscription: it is never disposed
        rx.max-to-min (rx, Default): Max() → Min()
        rx.merge-to-concat (rx, Default): Merge(a, b) → Concat(a, b)
        rx.merge-to-switch (rx, Default): Merge() → Switch(), SelectMany(f) → Select(f).Switch(): drop the older inner streams
        rx.min-to-max (rx, Default): Min() → Max()
        rx.race-to-merge (rx, Default): Amb(a, b) → Merge(a, b)
        rx.reduce-to-scan (rx, Default): Aggregate(f) → Scan(f): every result on the way
        rx.remove-append (rx, Default): remove Append(x)
        rx.remove-catch (rx, Default): remove Catch(f) and OnErrorResumeNext(x)
        rx.remove-debounce (rx, Default): remove Throttle(t)
        rx.remove-default-if-empty (rx, Default): remove DefaultIfEmpty(x)
        rx.remove-delay (rx, Default): remove Delay(t) and DelaySubscription(t)
        rx.remove-distinct (rx, Default): remove Distinct() and DistinctUntilChanged()
        rx.remove-filter (rx, Default): remove Where(p)
        rx.remove-finally (rx, Default): remove Finally(f)
        rx.remove-repeat (rx, Default): remove Repeat(n)
        rx.remove-retry (rx, Default): remove Retry(n)
        rx.remove-scheduler (rx, Strong): remove ObserveOn(s), SubscribeOn(s) and Synchronize()
        rx.remove-share (rx, Default): remove Publish().RefCount(), Replay().RefCount() and Share(): every subscriber starts the source again
        rx.remove-start-with (rx, Default): remove StartWith(x) and Prepend(x)
        rx.remove-take (rx, Default): remove Take(n)
        rx.remove-take-until (rx, Default): remove TakeUntil(other)
        rx.remove-tap (rx, Default): remove Do(f)
        rx.remove-throttle (rx, Default): remove Sample(t)
        rx.remove-timeout (rx, Default): remove Timeout(t)
        rx.replay-to-publish (rx, Default): Replay() → Publish(): late subscribers miss the earlier values
        rx.scan-to-reduce (rx, Default): Scan(f) → Aggregate(f): only the last result
        rx.skip-last-to-take-last (rx, Default): SkipLast(n) → TakeLast(n)
        rx.skip-to-take (rx, Default): Skip(n) → Take(n)
        rx.skip-until-to-take-until (rx, Default): SkipUntil(other) → TakeUntil(other)
        rx.skip-while-to-take-while (rx, Default): SkipWhile(p) → TakeWhile(p)
        rx.switch-to-merge (rx, Default): Switch() → Merge(): keep the older inner streams too
        rx.take-last-to-skip-last (rx, Default): TakeLast(n) → SkipLast(n)
        rx.take-to-skip (rx, Default): Take(n) → Skip(n)
        rx.take-until-to-skip-until (rx, Default): TakeUntil(other) → SkipUntil(other)
        rx.take-while-to-skip-while (rx, Default): TakeWhile(p) → SkipWhile(p)
        rx.throttle-to-debounce (rx, Default): Sample(t) → Throttle(t): send only after a pause
        rx.with-latest-from-to-combine-latest (rx, Default): a.WithLatestFrom(b) → a.CombineLatest(b): b sends values too
        rx.zip-to-combine-latest (rx, Default): Zip(a, b) → CombineLatest(a, b)
        statement.break-to-continue (statement, Default): break → continue
        statement.continue-to-break (statement, Default): continue → break
        statement.remove-break (statement, Default): remove break in a loop
        statement.remove-continue (statement, Default): remove continue
        statement.remove-expression (statement, Default): remove an assignment, increment, await or call whose value is unused
        statement.remove-goto (statement, Default): remove goto
        statement.remove-return (statement, Default): remove return;
        statement.remove-throw (statement, Default): remove throw
        statement.remove-void-call (statement, Default): remove a call to a void method
        statement.remove-yield-break (statement, Default): remove yield break
        statement.remove-yield-return (statement, Default): remove yield return
        store.dispatch.skip (store, Default): do not dispatch: () => dispatcher.Dispatch(action) → () => { }
        store.dispatch.twice (store, Strong): dispatch an action two times
        store.effect.ignore-action (store, Default): an effect does nothing: => api.LoadAsync() → => Task.CompletedTask
        store.middleware.allow-action (store, Default): MayDispatchAction returns true
        store.middleware.block-action (store, Default): MayDispatchAction returns false
        store.reducer.drop-update (store, Default): a reducer keeps the old value of one member of the state
        store.reducer.ignore-action (store, Default): a reducer returns the state it was given
        string.elementat-to-nul (string, Default): s.ElementAt(i) → '\0'
        string.empty-field-to-filled (string, Default): string.Empty → "mutate.net"
        string.empty-to-filled (string, Default): "" → "mutate.net"
        string.endswith-to-startswith (string, Default): EndsWith() → StartsWith()
        string.indexof-to-lastindexof (string, Default): IndexOf() → LastIndexOf()
        string.indexofany-to-lastindexofany (string, Default): IndexOfAny() → LastIndexOfAny()
        string.interpolated-to-empty (string, Default): $"..." → ""
        string.isnullor-to-null-check (string, Default): string.IsNullOrEmpty(s) → s is null
        string.isnullorempty-to-empty-check (string, Default): string.IsNullOrEmpty(s) → s == ""
        string.isnullorwhitespace-to-blank-check (string, Default): string.IsNullOrWhiteSpace(s) → s?.Trim() == ""
        string.isnullorwhitespace-to-isnullorempty (string, Default): string.IsNullOrWhiteSpace(s) → string.IsNullOrEmpty(s)
        string.lastindexof-to-indexof (string, Default): LastIndexOf() → IndexOf()
        string.lastindexofany-to-indexofany (string, Default): LastIndexOfAny() → IndexOfAny()
        string.padleft-to-padright (string, Default): PadLeft() → PadRight()
        string.padright-to-padleft (string, Default): PadRight() → PadLeft()
        string.startswith-to-endswith (string, Default): StartsWith() → EndsWith()
        string.substring-to-empty (string, Default): s.Substring(i) → ""
        string.to-empty (string, Default): "text" → ""
        string.tolower-to-toupper (string, Default): ToLower() → ToUpper()
        string.tolowerinvariant-to-toupperinvariant (string, Default): ToLowerInvariant() → ToUpperInvariant()
        string.toupper-to-tolower (string, Default): ToUpper() → ToLower()
        string.toupperinvariant-to-tolowerinvariant (string, Default): ToUpperInvariant() → ToLowerInvariant()
        string.trim-to-empty (string, Default): s.Trim() → ""
        string.trimend-to-trimstart (string, Default): TrimEnd() → TrimStart()
        string.trimstart-to-trimend (string, Default): TrimStart() → TrimEnd()
        switch.remove-arm (switch, Strong): remove a switch expression arm (not the discard arm)
        switch.remove-section (switch, Strong): remove a switch statement section (not the default section)
        time.add-negate (time, Strong): d.AddDays(n) → d.AddDays(-n)
        time.add-to-subtract (time, Strong): d.Add(t) → d.Subtract(t)
        time.subtract-to-add (time, Strong): d.Subtract(t) → d.Add(t)
        unary.plus-to-minus (unary, Default): +x → -x
        unary.postdec-to-postinc (unary, Default): x-- → x++
        unary.postinc-to-postdec (unary, Default): x++ → x--
        unary.predec-to-preinc (unary, Default): --x → ++x
        unary.preinc-to-predec (unary, Default): ++x → --x
        unary.remove-bitwise-not (unary, Default): ~x → x
        unary.remove-negate (unary, Default): -x → x
        with.remove (with, Strong): x with { A = 1 } → x
        il.arith.add-to-sub (il, Default): IL: add → sub (also the overflow-checked forms)
        il.arith.div-to-mul (il, Default): IL: div → mul
        il.arith.mul-to-div (il, Default): IL: mul → div
        il.arith.rem-to-mul (il, Default): IL: rem → mul
        il.arith.sub-to-add (il, Default): IL: sub → add
        il.bitwise.and-to-or (il, Default): IL: and → or
        il.bitwise.or-to-and (il, Default): IL: or → and
        il.bitwise.shl-to-shr (il, Default): IL: shl → shr
        il.bitwise.shr-to-shl (il, Default): IL: shr → shl
        il.bitwise.xor-to-and (il, Default): IL: xor → and
        il.boolean.false-to-true (il, Default): IL: a false constant → true
        il.boolean.true-to-false (il, Default): IL: a true constant → false
        il.branch.eq-to-ne (il, Default): IL conditional branch (beq, bne, blt, ble, bgt, bge): == → !=
        il.branch.false-to-true (il, Default): IL: brfalse → brtrue (the branch's condition negated)
        il.branch.ge-to-gt (il, Default): IL conditional branch (beq, bne, blt, ble, bgt, bge): >= → >
        il.branch.ge-to-lt (il, Default): IL conditional branch (beq, bne, blt, ble, bgt, bge): >= → <
        il.branch.gt-to-ge (il, Default): IL conditional branch (beq, bne, blt, ble, bgt, bge): > → >=
        il.branch.gt-to-le (il, Default): IL conditional branch (beq, bne, blt, ble, bgt, bge): > → <=
        il.branch.le-to-gt (il, Default): IL conditional branch (beq, bne, blt, ble, bgt, bge): <= → >
        il.branch.le-to-lt (il, Default): IL conditional branch (beq, bne, blt, ble, bgt, bge): <= → <
        il.branch.lt-to-ge (il, Default): IL conditional branch (beq, bne, blt, ble, bgt, bge): < → >=
        il.branch.lt-to-le (il, Default): IL conditional branch (beq, bne, blt, ble, bgt, bge): < → <=
        il.branch.ne-to-eq (il, Default): IL conditional branch (beq, bne, blt, ble, bgt, bge): != → ==
        il.branch.true-to-false (il, Default): IL: brtrue → brfalse (the branch's condition negated)
        il.compare.eq-to-ne (il, Default): IL comparison (ceq, cgt, clt and their negations): == → !=
        il.compare.ge-to-gt (il, Default): IL comparison (ceq, cgt, clt and their negations): >= → >
        il.compare.ge-to-lt (il, Default): IL comparison (ceq, cgt, clt and their negations): >= → <
        il.compare.gt-to-ge (il, Default): IL comparison (ceq, cgt, clt and their negations): > → >=
        il.compare.gt-to-le (il, Default): IL comparison (ceq, cgt, clt and their negations): > → <=
        il.compare.le-to-gt (il, Default): IL comparison (ceq, cgt, clt and their negations): <= → >
        il.compare.le-to-lt (il, Default): IL comparison (ceq, cgt, clt and their negations): <= → <
        il.compare.lt-to-ge (il, Default): IL comparison (ceq, cgt, clt and their negations): < → >=
        il.compare.lt-to-le (il, Default): IL comparison (ceq, cgt, clt and their negations): < → <=
        il.compare.ne-to-eq (il, Default): IL comparison (ceq, cgt, clt and their negations): != → ==
        il.number.increment (il, Default): IL: a number constant n → n + 1
        il.string.empty-to-text (il, Default): IL: "" → "mutate.net"
        il.string.to-empty (il, Default): IL: a string constant → ""
        arch.reverse-dependency (architecture, Default): namespace B uses A → A also uses B (a layer depends on the one above it)
        arch.sibling-dependency (architecture, Default): a type uses a project of the solution that is unrelated to its own project
        arch.unseal (architecture, Default): sealed class → class
        arch.make-public (architecture, Default): internal type → public type
        arch.drop-suffix (architecture, Default): AccountService → Account, for a suffix that several types share
        arch.move-namespace (architecture, Default): a type with a shared suffix moves to the parent namespace
        arch.skip-layer (architecture, Strong): namespace A uses B and B uses C → A also uses C (a layer is skipped)
        arch.peer-dependency (architecture, Strong): namespaces A and B both use C, but not each other → A uses B (two features or two adapters get tied)
        arch.dependent-dependency (architecture, Strong): a type uses a project that depends on its own project
        arch.package-dependency (architecture, Strong): a type uses a package that only other projects of the solution use
        arch.drop-interface-prefix (architecture, Strong): IContractRepository → ContractRepository
        arch.make-mutable (architecture, Strong): a readonly field of an immutable type → not readonly
        arch.remove-attribute (architecture, Strong): an attribute that several types carry is removed from one
        """);

    [Fact]
    public void Equivalent_mutant_filters() => Check(MutationEngine.EquivalentFilters, """
        equivalent.arithmetic-identity (equivalent, Default): x * 1 ↔ x / 1 on integers, float and double; x + 0 ↔ x - 0 on integers
        equivalent.shift-by-zero (equivalent, Default): <<, >> and >>> by 0 (or by a count the operand's width masks to 0) all leave x as it is
        equivalent.unreachable-boundary (equivalent, Default): < ↔ <= and > ↔ >= against a constant the other operand's integer type cannot hold (b < 300 on a byte)
        equivalent.coalesce-null (equivalent, Default): a ?? null → a, and a ?? null → null ?? a
        equivalent.case-swap-no-letters (equivalent, Default): ToUpper ↔ ToLower (and the Invariant pair) on a constant string of ASCII characters with no letters
        equivalent.trim-constant (equivalent, Default): Trim() → "" and TrimStart() ↔ TrimEnd() on a constant string for which both give the same text
        equivalent.single-element-linq (equivalent, Default): First ↔ Last, Min ↔ Max, MinBy ↔ MaxBy, OrderBy ↔ OrderByDescending, Order ↔ OrderDescending on an array written with one element
        equivalent.order-then-count (equivalent, Default): OrderBy ↔ OrderByDescending and Order ↔ OrderDescending by a built-in key, followed directly by Count(), LongCount() or Any()
        equivalent.round-integer (equivalent, Default): Math.Floor ↔ Math.Ceiling (and MathF) of a value that is an integer (int, long, ... converted to double, float or decimal)
        equivalent.redundant-jump (equivalent, Default): removing a return;, yield break; or continue; that only skips to where control goes anyway (the last statement of an if branch that ends the body or loop body)
        equivalent.constant-value (equivalent, Default): the mutant is a constant with the original's value and type (-0 → 0, 1 < 2 → 1 <= 2, a constant true condition → true)
        """);
}
