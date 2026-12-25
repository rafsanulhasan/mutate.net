using MutateNet.Core;

namespace MutateNet.FSharp.Tests;

/// <summary>The list of mutators that <c>list-mutators</c> shows, and what a run's options select from it.</summary>
public sealed class MutatorListTests
{
    [Fact]
    public void Lists_every_mutator_with_its_group_profile_and_description() =>
        Assert.Equal(
            """
            arith.plus-to-minus [arithmetic, default] + → -
            arith.minus-to-plus [arithmetic, default] - → +
            arith.mul-to-div [arithmetic, default] * → /
            arith.div-to-mul [arithmetic, default] / → *
            arith.mod-to-mul [arithmetic, default] % → *
            rel.lt-to-le [relational, default] < → <=
            rel.lt-to-ge [relational, default] < → >=
            rel.lt-to-gt [relational, strong] < → >
            rel.lt-to-eq [relational, strong] < → =
            rel.lt-to-ne [relational, strong] < → <>
            rel.le-to-lt [relational, default] <= → <
            rel.le-to-gt [relational, default] <= → >
            rel.le-to-ge [relational, strong] <= → >=
            rel.le-to-eq [relational, strong] <= → =
            rel.le-to-ne [relational, strong] <= → <>
            rel.gt-to-ge [relational, default] > → >=
            rel.gt-to-le [relational, default] > → <=
            rel.gt-to-lt [relational, strong] > → <
            rel.gt-to-eq [relational, strong] > → =
            rel.gt-to-ne [relational, strong] > → <>
            rel.ge-to-gt [relational, default] >= → >
            rel.ge-to-lt [relational, default] >= → <
            rel.ge-to-le [relational, strong] >= → <=
            rel.ge-to-eq [relational, strong] >= → =
            rel.ge-to-ne [relational, strong] >= → <>
            eq.eq-to-ne [equality, default] = → <>
            eq.eq-to-lt [equality, strong] = → <
            eq.eq-to-le [equality, strong] = → <=
            eq.eq-to-gt [equality, strong] = → >
            eq.eq-to-ge [equality, strong] = → >=
            eq.ne-to-eq [equality, default] <> → =
            eq.ne-to-lt [equality, strong] <> → <
            eq.ne-to-le [equality, strong] <> → <=
            eq.ne-to-gt [equality, strong] <> → >
            eq.ne-to-ge [equality, strong] <> → >=
            logic.and-to-or [logical, default] && → ||
            logic.or-to-and [logical, default] || → &&
            bit.and-to-or [bitwise, default] &&& → |||
            bit.or-to-and [bitwise, default] ||| → &&&
            bit.xor-to-and [bitwise, default] ^^^ → &&&
            bit.shl-to-shr [bitwise, default] <<< → >>>
            bit.shr-to-shl [bitwise, default] >>> → <<<
            bit.xor-to-not [bitwise, default] a ^^^ b → ~~~(a ^^^ b)
            unary.remove-negate [unary, default] -x → x
            unary.plus-to-minus [unary, default] +x → -x
            unary.remove-bitwise-not [unary, default] ~~~x → x
            logic.remove-not [logical, default] not x → x
            bool.true-to-false [boolean, default] true → false
            bool.false-to-true [boolean, default] false → true
            conditional.to-true [conditional, default] condition → true
            conditional.to-false [conditional, default] condition → false
            conditional.negate [conditional, default] if c then → if not (c) then
            null.coalesce-left [null, default] defaultArg a b, Option.defaultValue b a → Option.get a
            null.coalesce-right [null, default] defaultArg a b, Option.defaultValue b a → b
            pattern.negate [pattern, default] x :? T → not (x :? T)
            pattern.or-to-and [pattern, default] | P | Q → | P & Q
            pattern.and-to-or [pattern, default] | P & Q → | P | Q
            string.to-empty [string, default] "text" → ""
            string.empty-to-filled [string, default] "" → "mutate.net"
            string.interpolated-to-empty [string, default] $"..." → ""
            string.empty-field-to-filled [string, default] String.Empty → "mutate.net"
            string.isnullor-to-null-check [string, default] String.IsNullOrEmpty s → isNull s
            string.isnullorempty-to-empty-check [string, default] String.IsNullOrEmpty s → s = ""
            string.isnullorwhitespace-to-isnullorempty [string, default] String.IsNullOrWhiteSpace s → String.IsNullOrEmpty s
            string.isnullorwhitespace-to-blank-check [string, default] String.IsNullOrWhiteSpace s → s is not null and s.Trim() = ""
            string.trim-to-empty [string, default] s.Trim() → ""
            string.substring-to-empty [string, default] s.Substring i → ""
            string.elementat-to-nul [string, default] s.ElementAt i → '\000'
            number.to-zero [number, default] a number literal → 0
            number.zero-to-one [number, default] 0 → 1
            collection.list-to-empty [collection, default] [ a; b ] → []
            collection.array-to-empty [collection, default] [| a; b |] → [||]
            collection.empty-list-to-default [collection, default] [] → [ Unchecked.defaultof<_> ]
            collection.empty-array-to-default [collection, default] [||] → [| Unchecked.defaultof<_> |]
            initializer.object-to-empty [initializer, default] T(A = 1) → T(), where A is a property
            block.remove [block, default] { body } → () (or the default value)
            statement.remove-void-call [statement, default] remove a call that returns unit
            statement.remove-expression [statement, default] remove an assignment, a do! or a call piped to ignore
            statement.remove-throw [statement, default] remove a raise, failwith, invalidArg, invalidOp or nullArg in statement position
            statement.remove-yield-return [statement, default] remove a yield or yield!
            checked.remove [checked, default] Checked.int x → int x (and the Checked operators)
            async.configure-await-capture [async, default] ConfigureAwait(false) → resume on the caller's context (always, when a context is captured)
            async.configure-await-release [async, default] ConfigureAwait(true) → resume off the caller's context (always on the thread pool when a context is captured)
            async.whenall-to-whenany [async, default] Task.WhenAll() → Task.WhenAny()
            async.whenany-to-whenall [async, default] Task.WhenAny() → Task.WhenAll()
            parallel.first-item-only [parallel, default] Parallel.ForEach and Parallel.ForEachAsync handle only the first item
            parallel.ignore-failures [parallel, default] the exceptions of Parallel.ForEachAsync are lost
            linq.first-to-last [linq, default] List.head, First() → List.last, Last()
            linq.first-to-firstordefault [linq, default] List.head, First() → FirstOrDefault()
            linq.last-to-first [linq, default] List.last, Last() → List.head, First()
            linq.last-to-lastordefault [linq, default] List.last, Last() → LastOrDefault()
            linq.firstordefault-to-lastordefault [linq, default] List.tryHead, FirstOrDefault() → List.tryLast, LastOrDefault()
            linq.firstordefault-to-first [linq, default] List.tryHead, FirstOrDefault() → First()
            linq.lastordefault-to-firstordefault [linq, default] List.tryLast, LastOrDefault() → List.tryHead, FirstOrDefault()
            linq.lastordefault-to-last [linq, default] List.tryLast, LastOrDefault() → Last()
            linq.any-to-all [linq, default] List.exists, Any() → List.forall, All()
            linq.all-to-any [linq, default] List.forall, All() → List.exists, Any()
            linq.orderby-to-orderbydescending [linq, default] List.sortBy, OrderBy() → List.sortByDescending, OrderByDescending()
            linq.orderbydescending-to-orderby [linq, default] List.sortByDescending, OrderByDescending() → List.sortBy, OrderBy()
            linq.order-to-orderdescending [linq, default] List.sort, Order() → List.sortDescending, OrderDescending()
            linq.orderdescending-to-order [linq, default] List.sortDescending, OrderDescending() → List.sort, Order()
            linq.skip-to-take [linq, default] List.skip, Skip() → List.take, Take()
            linq.take-to-skip [linq, default] List.take, Take() → List.skip, Skip()
            linq.skipwhile-to-takewhile [linq, default] List.skipWhile, SkipWhile() → List.takeWhile, TakeWhile()
            linq.takewhile-to-skipwhile [linq, default] List.takeWhile, TakeWhile() → List.skipWhile, SkipWhile()
            linq.min-to-max [linq, default] List.min, Min() → List.max, Max()
            linq.max-to-min [linq, default] List.max, Max() → List.min, Min()
            linq.minby-to-maxby [linq, default] List.minBy, MinBy() → List.maxBy, MaxBy()
            linq.maxby-to-minby [linq, default] List.maxBy, MaxBy() → List.minBy, MinBy()
            linq.single-to-singleordefault [linq, default] List.exactlyOne, Single() → SingleOrDefault()
            linq.elementat-to-elementatordefault [linq, default] List.item, ElementAt() → ElementAtOrDefault()
            linq.singleordefault-to-single [linq, default] List.tryExactlyOne, SingleOrDefault() → Single()
            linq.elementatordefault-to-elementat [linq, default] List.tryItem, ElementAtOrDefault() → ElementAt()
            linq.sum-to-max [linq, default] List.sum, Sum() → Max()
            linq.average-to-min [linq, default] List.average, Average() → Min()
            linq.count-to-sum [linq, default] List.length, Count() → Sum()
            linq.remove-distinct [linq, default] remove List.distinct, Distinct()
            linq.remove-reverse [linq, default] remove List.rev, Reverse()
            linq.concat-to-except [linq, default] List.append, Concat() → Except()
            linq.except-to-concat [linq, default] List.except, Except() → Concat()
            linq.union-to-intersect [linq, default] Set.union, Union() → Set.intersect, Intersect()
            linq.intersect-to-union [linq, default] Set.intersect, Intersect() → Set.union, Union()
            math.floor-to-ceiling [math, default] floor, Math.Floor() → ceil, Math.Ceiling()
            math.ceiling-to-floor [math, default] ceil, Math.Ceiling() → floor, Math.Floor()
            math.min-to-max [math, default] min, Math.Min() → max, Math.Max()
            math.max-to-min [math, default] max, Math.Max() → min, Math.Min()
            math.exp-to-log [math, default] exp, Math.Exp() → log, Math.Log()
            math.log-to-exp [math, default] log, Math.Log() → exp, Math.Exp()
            math.sin-to-sinh [math, default] sin, Math.Sin() → sinh, Math.Sinh()
            math.sin-to-cos [math, default] sin, Math.Sin() → cos, Math.Cos()
            math.sin-to-tan [math, default] sin, Math.Sin() → tan, Math.Tan()
            math.cos-to-cosh [math, default] cos, Math.Cos() → cosh, Math.Cosh()
            math.cos-to-sin [math, default] cos, Math.Cos() → sin, Math.Sin()
            math.cos-to-tan [math, default] cos, Math.Cos() → tan, Math.Tan()
            math.tan-to-tanh [math, default] tan, Math.Tan() → tanh, Math.Tanh()
            math.tan-to-cos [math, default] tan, Math.Tan() → cos, Math.Cos()
            math.tan-to-sin [math, default] tan, Math.Tan() → sin, Math.Sin()
            math.sinh-to-sin [math, default] sinh, Math.Sinh() → sin, Math.Sin()
            math.sinh-to-cosh [math, default] sinh, Math.Sinh() → cosh, Math.Cosh()
            math.sinh-to-tanh [math, default] sinh, Math.Sinh() → tanh, Math.Tanh()
            math.cosh-to-cos [math, default] cosh, Math.Cosh() → cos, Math.Cos()
            math.cosh-to-sinh [math, default] cosh, Math.Cosh() → sinh, Math.Sinh()
            math.cosh-to-tanh [math, default] cosh, Math.Cosh() → tanh, Math.Tanh()
            math.tanh-to-tan [math, default] tanh, Math.Tanh() → tan, Math.Tan()
            math.tanh-to-cosh [math, default] tanh, Math.Tanh() → cosh, Math.Cosh()
            math.tanh-to-sinh [math, default] tanh, Math.Tanh() → sinh, Math.Sinh()
            math.asin-to-acos [math, default] asin, Math.Asin() → acos, Math.Acos()
            math.asin-to-atan [math, default] asin, Math.Asin() → atan, Math.Atan()
            math.acos-to-asin [math, default] acos, Math.Acos() → asin, Math.Asin()
            math.acos-to-atan [math, default] acos, Math.Acos() → atan, Math.Atan()
            math.atan-to-acos [math, default] atan, Math.Atan() → acos, Math.Acos()
            math.atan-to-asin [math, default] atan, Math.Atan() → asin, Math.Asin()
            string.startswith-to-endswith [string, default] StartsWith() → EndsWith()
            string.endswith-to-startswith [string, default] EndsWith() → StartsWith()
            string.trimstart-to-trimend [string, default] TrimStart() → TrimEnd()
            string.trimend-to-trimstart [string, default] TrimEnd() → TrimStart()
            string.toupper-to-tolower [string, default] ToUpper() → ToLower()
            string.tolower-to-toupper [string, default] ToLower() → ToUpper()
            string.toupperinvariant-to-tolowerinvariant [string, default] ToUpperInvariant() → ToLowerInvariant()
            string.tolowerinvariant-to-toupperinvariant [string, default] ToLowerInvariant() → ToUpperInvariant()
            string.padleft-to-padright [string, default] PadLeft() → PadRight()
            string.padright-to-padleft [string, default] PadRight() → PadLeft()
            string.indexof-to-lastindexof [string, default] IndexOf() → LastIndexOf()
            string.lastindexof-to-indexof [string, default] LastIndexOf() → IndexOf()
            string.indexofany-to-lastindexofany [string, default] IndexOfAny() → LastIndexOfAny()
            string.lastindexofany-to-indexofany [string, default] LastIndexOfAny() → IndexOfAny()
            math.minmagnitude-to-maxmagnitude [math, default] MinMagnitude() → MaxMagnitude()
            math.maxmagnitude-to-minmagnitude [math, default] MaxMagnitude() → MinMagnitude()
            math.log-to-pow [math, default] Log() → Pow()
            math.pow-to-log [math, default] Pow() → Log()
            math.asin-to-asinh [math, default] Asin() → Asinh()
            math.acos-to-acosh [math, default] Acos() → Acosh()
            math.atan-to-atanh [math, default] Atan() → Atanh()
            math.asinh-to-asin [math, default] Asinh() → Asin()
            math.asinh-to-acosh [math, default] Asinh() → Acosh()
            math.asinh-to-atanh [math, default] Asinh() → Atanh()
            math.acosh-to-acos [math, default] Acosh() → Acos()
            math.acosh-to-asinh [math, default] Acosh() → Asinh()
            math.acosh-to-atanh [math, default] Acosh() → Atanh()
            math.atanh-to-atan [math, default] Atanh() → Atan()
            math.atanh-to-acosh [math, default] Atanh() → Acosh()
            math.atanh-to-asinh [math, default] Atanh() → Asinh()
            math.bitincrement-to-bitdecrement [math, default] BitIncrement() → BitDecrement()
            math.bitdecrement-to-bitincrement [math, default] BitDecrement() → BitIncrement()
            math.reciprocalestimate-to-reciprocalsqrtestimate [math, default] ReciprocalEstimate() → ReciprocalSqrtEstimate()
            math.reciprocalsqrtestimate-to-reciprocalestimate [math, default] ReciprocalSqrtEstimate() → ReciprocalEstimate()
            math.reciprocalsqrtestimate-to-sqrt [math, default] ReciprocalSqrtEstimate() → Sqrt()
            linq.thenby-to-thenbydescending [linq, default] ThenBy() → ThenByDescending()
            linq.thenbydescending-to-thenby [linq, default] ThenByDescending() → ThenBy()
            linq.skiplast-to-takelast [linq, default] SkipLast() → TakeLast()
            linq.takelast-to-skiplast [linq, default] TakeLast() → SkipLast()
            linq.unionby-to-intersectby [linq, default] UnionBy() → IntersectBy()
            linq.intersectby-to-unionby [linq, default] IntersectBy() → UnionBy()
            linq.prepend-to-append [linq, default] Prepend() → Append()
            linq.append-to-prepend [linq, default] Append() → Prepend()
            rx.combine-latest-to-zip [rx, default] CombineLatest(a, b) → Zip(a, b)
            rx.zip-to-combine-latest [rx, default] Zip(a, b) → CombineLatest(a, b)
            rx.with-latest-from-to-combine-latest [rx, default] a.WithLatestFrom(b) → a.CombineLatest(b): b sends values too
            rx.merge-to-concat [rx, default] Merge(a, b) → Concat(a, b)
            rx.concat-to-merge [rx, default] Concat(a, b) → Merge(a, b)
            rx.switch-to-merge [rx, default] Switch() → Merge(): keep the older inner streams too
            rx.merge-to-switch [rx, default] Merge() → Switch(), SelectMany(f) → Select(f).Switch(): drop the older inner streams
            rx.race-to-merge [rx, default] Amb(a, b) → Merge(a, b)
            rx.take-to-skip [rx, default] Take(n) → Skip(n)
            rx.skip-to-take [rx, default] Skip(n) → Take(n)
            rx.take-while-to-skip-while [rx, default] TakeWhile(p) → SkipWhile(p)
            rx.skip-while-to-take-while [rx, default] SkipWhile(p) → TakeWhile(p)
            rx.take-until-to-skip-until [rx, default] TakeUntil(other) → SkipUntil(other)
            rx.skip-until-to-take-until [rx, default] SkipUntil(other) → TakeUntil(other)
            rx.take-last-to-skip-last [rx, default] TakeLast(n) → SkipLast(n)
            rx.skip-last-to-take-last [rx, default] SkipLast(n) → TakeLast(n)
            rx.debounce-to-throttle [rx, default] Throttle(t) → Sample(t): send while values keep coming
            rx.throttle-to-debounce [rx, default] Sample(t) → Throttle(t): send only after a pause
            rx.first-to-last [rx, default] FirstAsync() → LastAsync()
            rx.last-to-first [rx, default] LastAsync() → FirstAsync()
            rx.any-to-all [rx, default] Any(p) → All(p)
            rx.all-to-any [rx, default] All(p) → Any(p)
            rx.min-to-max [rx, default] Min() → Max()
            rx.max-to-min [rx, default] Max() → Min()
            rx.scan-to-reduce [rx, default] Scan(f) → Aggregate(f): only the last result
            rx.reduce-to-scan [rx, default] Aggregate(f) → Scan(f): every result on the way
            rx.replay-to-publish [rx, default] Replay() → Publish(): late subscribers miss the earlier values
            rx.remove-filter [rx, default] remove Where(p)
            rx.remove-distinct [rx, default] remove Distinct() and DistinctUntilChanged()
            rx.remove-debounce [rx, default] remove Throttle(t)
            rx.remove-throttle [rx, default] remove Sample(t)
            rx.remove-delay [rx, default] remove Delay(t) and DelaySubscription(t)
            rx.remove-start-with [rx, default] remove StartWith(x) and Prepend(x)
            rx.remove-append [rx, default] remove Append(x)
            rx.remove-default-if-empty [rx, default] remove DefaultIfEmpty(x)
            rx.remove-catch [rx, default] remove Catch(f) and OnErrorResumeNext(x)
            rx.remove-retry [rx, default] remove Retry(n)
            rx.remove-repeat [rx, default] remove Repeat(n)
            rx.remove-timeout [rx, default] remove Timeout(t)
            rx.remove-tap [rx, default] remove Do(f)
            rx.remove-finally [rx, default] remove Finally(f)
            rx.remove-take [rx, default] remove Take(n)
            rx.remove-take-until [rx, default] remove TakeUntil(other)
            rx.remove-share [rx, default] remove Publish().RefCount(), Replay().RefCount() and Share(): every subscriber starts the source again
            rx.remove-scheduler [rx, strong] remove ObserveOn(s), SubscribeOn(s) and Synchronize()
            rx.drop-error-handler [rx, default] Subscribe(onNext, onError) → Subscribe(onNext)
            rx.drop-completed-handler [rx, default] Subscribe(onNext, onCompleted) → Subscribe(onNext)
            rx.error-to-completed [rx, default] OnError(e) → OnCompleted()
            rx.leak-subscription [rx, default] subscription.DisposeWith(d) → subscription: it is never disposed
            store.reducer.ignore-action [store, default] a reducer or an Elmish update returns the state it was given
            store.reducer.drop-update [store, default] a reducer or an Elmish update keeps the old value of one field of the state
            store.effect.ignore-action [store, default] an effect does nothing: it returns Task.CompletedTask
            store.effect.drop-command [store, default] model, Cmd.ofMsg m → model, Cmd.none
            store.dispatch.twice [store, strong] dispatch an action two times
            store.middleware.allow-action [store, default] MayDispatchAction returns true
            store.middleware.block-action [store, default] MayDispatchAction returns false
            constant.increment [constant, all] n → n + 1
            constant.negate [constant, all] n → -n
            switch.remove-arm [switch, strong] remove a match arm (not the _ arm)
            with.remove [with, strong] { x with A = 1 } → x
            time.add-negate [time, strong] d.AddDays n → d.AddDays -n
            time.add-to-subtract [time, strong] d.Add t → d.Subtract t
            time.subtract-to-add [time, strong] d.Subtract t → d.Add t
            comparison.ignore-case [comparison, strong] StringComparison.Ordinal → OrdinalIgnoreCase (and every case-sensitive comparison)
            comparison.match-case [comparison, strong] StringComparison.OrdinalIgnoreCase → Ordinal (and every case-insensitive comparison)
            comparison.culture-swap [comparison, strong] StringComparison.CurrentCulture ↔ InvariantCulture (with or without IgnoreCase)
            culture.invariant-to-current [culture, strong] CultureInfo.InvariantCulture → CultureInfo.CurrentCulture
            culture.current-to-invariant [culture, strong] CultureInfo.CurrentCulture → CultureInfo.InvariantCulture
            culture.remove-provider [culture, strong] drop an IFormatProvider argument: x.ToString(c) → x.ToString()
            parallel.one-at-a-time [parallel, strong] Parallel.ForEach and Parallel.ForEachAsync run one item at a time
            argument.remove-optional [argument, strong] drop an argument to an optional parameter: M(a, b) → M(a)
            return.default [return, strong] the returned value → the default of its type (0, false, None)
            return.empty-string [return, strong] a returned string → ""
            return.empty-collection [return, strong] a returned list, array, seq, set, map or .NET collection → an empty one
            exception.to-base [exception, strong] raise (XException m) → raise (Exception m), invalidOp m → failwith m
            """.ReplaceLineEndings("\n").Split('\n'),
            FSharpMutators.All.Where(m => m.Group != "regex").Select(m => $"{m.Id} [{m.Group}, {m.Profile.ToString().ToLowerInvariant()}] {m.Description}"));

    [Fact]
    public void Regular_expressions_use_the_mutators_that_csharp_has() =>
        Assert.Equal(
            [
                "regex.anchor-removal", "regex.quantifier-removal", "regex.quantifier-to-lazy", "regex.quantifier-quantity", "regex.class-negation",
                "regex.class-child-removal", "regex.class-to-any", "regex.class-range", "regex.shorthand-negation", "regex.shorthand-to-any",
                "regex.shorthand-nullification", "regex.unicode-negation", "regex.group-to-noncapturing", "regex.lookaround-negation",
            ],
            FSharpMutators.All.Where(m => m.Group == "regex").Select(m => m.Id));

    [Fact]
    public void Descriptions_are_found_by_id() => Assert.Equal("true → false", FSharpMutators.Describe("bool.true-to-false"));

    [Fact]
    public void Operators_and_numbers_are_described_by_what_they_change()
    {
        List<FSharpCandidate> found = FSharpCode.Find("module M\nlet f a b = a < b + 5L\nlet g = not true\n", _ => true);

        Assert.Equal(
            ["< → <=", "< → >=", "< → >", "< → =", "< → <>", "+ → -", "5L → 0L", "n → n + 1", "n → -n", "not x → x", "true → false"],
            found.Select(c => c.Description));
    }

    [Fact]
    public void A_selection_knows_profiles_inclusions_and_exclusions()
    {
        Func<string, bool> selected = FSharpMutators.Selection(MutationFilter.All with { IncludeMutators = ["with.*"], ExcludeMutators = ["bool.*"] });

        Assert.True(selected("arith.plus-to-minus"));
        Assert.True(selected("with.remove"));
        Assert.False(selected("switch.remove-arm"));
        Assert.False(selected("bool.true-to-false"));
        Assert.False(selected("no.such-mutator"));
    }
}
