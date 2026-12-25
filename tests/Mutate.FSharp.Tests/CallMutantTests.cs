namespace MutateNet.FSharp.Tests;

/// <summary>Methods, constructors and named values: every mutant of small sources.</summary>
public sealed class CallMutantTests
{
    [Fact]
    public void String_methods_are_replaced_by_what_they_check_or_return() =>
        FSharpCode.HasMutants(
            """
            module M
            open System
            open System.Linq
            let empty (s: string) = String.IsNullOrEmpty s
            let emptyParens (s: string) = String.IsNullOrEmpty(s.Trim())
            let blank (s: string) = String.IsNullOrWhiteSpace s
            let trim (s: string) = s.Trim()
            let trimChars (s: string) = s.Trim('a')
            let sub (s: string) = s.Substring 1
            let sub2 (s: string) = s.Substring(1, 2)
            let at (s: string) = s.ElementAt 1
            let atOr (s: string) = s.ElementAtOrDefault 1
            let atList (s: int list) = s.ElementAt 1
            let field = String.Empty
            let notField = Guid.Empty
            let own (s: string) = s.Length.ToString()
            let starts (s: string) = s.StartsWith("a", StringComparison.Ordinal)
            let joined (s: string) = String.Join(",", s)
            """,
            """
            string.isnullor-to-null-check: String.IsNullOrEmpty s -> isNull (s)
            string.isnullorempty-to-empty-check: String.IsNullOrEmpty s -> (s) = ""
            string.isnullor-to-null-check: String.IsNullOrEmpty(s.Trim()) -> isNull (s.Trim())
            string.isnullorempty-to-empty-check: String.IsNullOrEmpty(s.Trim()) -> (s.Trim()) = ""
            string.trim-to-empty: s.Trim() -> ""
            string.isnullor-to-null-check: String.IsNullOrWhiteSpace s -> isNull (s)
            string.isnullorwhitespace-to-isnullorempty: String.IsNullOrWhiteSpace s -> String.IsNullOrEmpty s
            string.isnullorwhitespace-to-blank-check: String.IsNullOrWhiteSpace s -> not (isNull (s)) && (s).Trim() = ""
            string.trim-to-empty: s.Trim() -> ""
            string.trim-to-empty: s.Trim('a') -> ""
            string.substring-to-empty: s.Substring 1 -> ""
            string.substring-to-empty: s.Substring(1, 2) -> ""
            linq.elementat-to-elementatordefault: s.ElementAt 1 -> s.ElementAtOrDefault 1
            string.elementat-to-nul: s.ElementAt 1 -> '\000'
            linq.elementatordefault-to-elementat: s.ElementAtOrDefault 1 -> s.ElementAt 1
            string.elementat-to-nul: s.ElementAtOrDefault 1 -> '\000'
            linq.elementat-to-elementatordefault: s.ElementAt 1 -> s.ElementAtOrDefault 1
            string.empty-field-to-filled: String.Empty -> "mutate.net" [once]
            string.startswith-to-endswith: s.StartsWith("a", StringComparison.Ordinal) -> s.EndsWith("a", StringComparison.Ordinal)
            string.to-empty: "a" -> ""
            comparison.ignore-case: StringComparison.Ordinal -> StringComparison.OrdinalIgnoreCase
            string.to-empty: "," -> ""
            """,
            "!number.*", "!constant.*", "!return.*");

    [Fact]
    public void String_methods_swap_with_their_opposite() =>
        FSharpCode.HasMutants(
            """
            module M
            let f (s: string) =
                s.StartsWith 'a' |> ignore
                s.EndsWith 'a' |> ignore
                s.TrimStart() |> ignore
                s.TrimEnd() |> ignore
                s.ToUpper() |> ignore
                s.ToLower() |> ignore
                s.ToUpperInvariant() |> ignore
                s.ToLowerInvariant() |> ignore
                s.PadLeft 3 |> ignore
                s.PadRight 3 |> ignore
                s.IndexOf 'a' |> ignore
                s.LastIndexOf 'a' |> ignore
                s.IndexOfAny [| 'a' |] |> ignore
                s.LastIndexOfAny [| 'a' |] |> ignore
            """,
            """
            string.startswith-to-endswith: s.StartsWith 'a' -> s.EndsWith 'a'
            string.endswith-to-startswith: s.EndsWith 'a' -> s.StartsWith 'a'
            string.trimstart-to-trimend: s.TrimStart() -> s.TrimEnd()
            string.trimend-to-trimstart: s.TrimEnd() -> s.TrimStart()
            string.toupper-to-tolower: s.ToUpper() -> s.ToLower()
            string.tolower-to-toupper: s.ToLower() -> s.ToUpper()
            string.toupperinvariant-to-tolowerinvariant: s.ToUpperInvariant() -> s.ToLowerInvariant()
            string.tolowerinvariant-to-toupperinvariant: s.ToLowerInvariant() -> s.ToUpperInvariant()
            string.padleft-to-padright: s.PadLeft 3 -> s.PadRight 3
            string.padright-to-padleft: s.PadRight 3 -> s.PadLeft 3
            string.indexof-to-lastindexof: s.IndexOf 'a' -> s.LastIndexOf 'a'
            string.lastindexof-to-indexof: s.LastIndexOf 'a' -> s.IndexOf 'a'
            string.indexofany-to-lastindexofany: s.IndexOfAny [| 'a' |] -> s.LastIndexOfAny [| 'a' |]
            string.lastindexofany-to-indexofany: s.LastIndexOfAny [| 'a' |] -> s.IndexOfAny [| 'a' |]
            """,
            "string.*");

    [Fact]
    public void Comparisons_and_cultures_swap() =>
        FSharpCode.HasMutants(
            """
            module M
            open System
            open System.Globalization
            let a1 (a: string) b = a.Equals(b, StringComparison.Ordinal)
            let a2 (a: string) b = a.Equals(b, StringComparison.OrdinalIgnoreCase)
            let a3 (a: string) b = a.Equals(b, StringComparison.CurrentCulture)
            let a4 (a: string) b = a.Equals(b, StringComparison.CurrentCultureIgnoreCase)
            let a5 (a: string) b = a.Equals(b, StringComparison.InvariantCulture)
            let a6 (a: string) b = a.Equals(b, StringComparison.InvariantCultureIgnoreCase)
            let b1 = StringComparer.Ordinal
            let b2 = System.StringComparer.OrdinalIgnoreCase
            let c1 = CultureInfo.InvariantCulture
            let c2 = CultureInfo.CurrentCulture
            let c3 = System.Globalization.CultureInfo.CurrentUICulture
            let c4 = NumberFormatInfo.InvariantInfo
            let c5 = NumberFormatInfo.CurrentInfo
            let c6 = DateTimeFormatInfo.InvariantInfo
            let c7 = DateTimeFormatInfo.CurrentInfo
            let c8 = CultureInfo.InvariantCulture.Name
            let c9 = CultureInfo.InstalledUICulture
            type Kind = Ordinal | CurrentCulture
            let d1 = Kind.Ordinal
            let d2 = Kind.CurrentCulture
            """,
            """
            comparison.ignore-case: StringComparison.Ordinal -> StringComparison.OrdinalIgnoreCase
            comparison.match-case: StringComparison.OrdinalIgnoreCase -> StringComparison.Ordinal
            comparison.ignore-case: StringComparison.CurrentCulture -> StringComparison.CurrentCultureIgnoreCase
            comparison.culture-swap: StringComparison.CurrentCulture -> StringComparison.InvariantCulture
            comparison.match-case: StringComparison.CurrentCultureIgnoreCase -> StringComparison.CurrentCulture
            comparison.culture-swap: StringComparison.CurrentCultureIgnoreCase -> StringComparison.InvariantCultureIgnoreCase
            comparison.ignore-case: StringComparison.InvariantCulture -> StringComparison.InvariantCultureIgnoreCase
            comparison.culture-swap: StringComparison.InvariantCulture -> StringComparison.CurrentCulture
            comparison.match-case: StringComparison.InvariantCultureIgnoreCase -> StringComparison.InvariantCulture
            comparison.culture-swap: StringComparison.InvariantCultureIgnoreCase -> StringComparison.CurrentCultureIgnoreCase
            comparison.ignore-case: StringComparer.Ordinal -> StringComparer.OrdinalIgnoreCase [once]
            comparison.match-case: System.StringComparer.OrdinalIgnoreCase -> System.StringComparer.Ordinal [once]
            culture.invariant-to-current: CultureInfo.InvariantCulture -> CultureInfo.CurrentCulture [once]
            culture.current-to-invariant: CultureInfo.CurrentCulture -> CultureInfo.InvariantCulture [once]
            culture.current-to-invariant: System.Globalization.CultureInfo.CurrentUICulture -> System.Globalization.CultureInfo.InvariantCulture [once]
            culture.invariant-to-current: NumberFormatInfo.InvariantInfo -> NumberFormatInfo.CurrentInfo [once]
            culture.current-to-invariant: NumberFormatInfo.CurrentInfo -> NumberFormatInfo.InvariantInfo [once]
            culture.invariant-to-current: DateTimeFormatInfo.InvariantInfo -> DateTimeFormatInfo.CurrentInfo [once]
            culture.current-to-invariant: DateTimeFormatInfo.CurrentInfo -> DateTimeFormatInfo.InvariantInfo [once]
            culture.invariant-to-current: CultureInfo.InvariantCulture.Name -> CultureInfo.CurrentCulture.Name [once]
            """,
            "comparison.*", "culture.*");

    [Fact]
    public void Format_providers_are_dropped_where_an_overload_has_none() =>
        FSharpCode.HasMutants(
            """
            module M
            open System
            open System.Globalization
            let c = CultureInfo.InvariantCulture
            let a (x: int) = x.ToString(c)
            let b (x: int) = x.ToString("N0", c)
            let b1 (x: int) = x.ToString("N0")
            let named (x: int) = x.ToString(format = "N0", provider = c)
            let parse (s: string) = Int32.Parse(s, c)
            let parse2 (s: string) = Int32.Parse(s, NumberStyles.Any, c)
            let format (x: int) = String.Format(c, "{0}", x)
            let convert (x: obj) = Convert.ToString(x, c)
            let shared (x: float) = Double.TryParse("1", NumberStyles.Any, c)
            let date (d: DateTime) =
                d.ToString("d",
                    c)
            let spaced (x: int) = x.ToString (c)
            """,
            """
            culture.remove-provider: x.ToString(c) -> x.ToString()
            culture.remove-provider: x.ToString("N0", c) -> x.ToString("N0")
            culture.remove-provider: x.ToString(format = "N0", provider = c) -> x.ToString(format = "N0")
            culture.remove-provider: Int32.Parse(s, c) -> Int32.Parse(s)
            culture.remove-provider: Int32.Parse(s, NumberStyles.Any, c) -> Int32.Parse(s, NumberStyles.Any)
            culture.remove-provider: String.Format(c, "{0}", x) -> String.Format("{0}", x)
            culture.remove-provider: Convert.ToString(x, c) -> Convert.ToString(x)
            culture.remove-provider: x.ToString (c) -> x.ToString()
            """,
            "culture.remove-provider", "argument.*");

    [Fact]
    public void Optional_arguments_are_dropped_unless_they_look_like_the_default() =>
        FSharpCode.HasMutants(
            """
            module M
            open System.Runtime.CompilerServices
            type T() =
                static member F(a: int, ?b: int, ?c: string) = a
                static member G(a: int, ?b: int) = a
                static member G(a: int) = a
                static member H([<CallerMemberName>] ?name: string) = name
                static member L([<CallerLineNumber>] ?line: int) = line
                static member P([<CallerFilePath>] ?path: string) = path
                static member O(?x: obj) = x
                static member R(a: int, b: int) = a
            let f1 = T.F 1
            let f2 = T.F(1, 2)
            let f3 = T.F(1, 2, "x")
            let f4 = T.F(1, b = 2)
            let f5 = T.F(1, c = "x", b = 2)
            let f6 = T.F(1, ?b = Some 2)
            let f7 = T.F(1, ?b = None)
            let f8 = T.F(1, 0)
            let f9 = T.F(1, 2, null)
            let f10 = T.F(1, b = 0)
            let g = T.G(1, 2)
            let h = T.H("x")
            let l = T.L(5)
            let p = T.P("x")
            let o1 = T.O(null)
            let o2 = T.O(false)
            let o3 = T.O(true)
            let o4 = T.O(1)
            let r = T.R(1, 2)
            let many = T.F(1,
                           2)
            """,
            """
            argument.remove-optional: T.F(1, 2) -> T.F(1) [once]
            argument.remove-optional: T.F(1, 2, "x") -> T.F(1, 2) [once]
            argument.remove-optional: T.F(1, b = 2) -> T.F(1) [once]
            argument.remove-optional: T.F(1, c = "x", b = 2) -> T.F(1, b = 2) [once]
            argument.remove-optional: T.F(1, c = "x", b = 2) -> T.F(1, c = "x") [once]
            argument.remove-optional: T.F(1, ?b = Some 2) -> T.F(1) [once]
            argument.remove-optional: T.H("x") -> T.H() [once]
            argument.remove-optional: T.L(5) -> T.L() [once]
            argument.remove-optional: T.P("x") -> T.P() [once]
            argument.remove-optional: T.O(true) -> T.O() [once]
            argument.remove-optional: T.O(1) -> T.O() [once]
            """,
            "argument.*");

    [Fact]
    public void Constructors_lose_the_properties_they_set_and_optional_arguments() =>
        FSharpCode.HasMutants(
            """
            module M
            open System
            type S() =
                member val Title = "" with get, set
                member val Size = 1 with get, set
            type C(?size: int) =
                member val Title = "" with get, set
            let a = S(Title = "x")
            let b = S(Title = "x", Size = 2)
            let c = S()
            let d = new S(Title = "x")
            let e = C(5)
            let f = C(size = 5)
            let g = C(5, Title = "x")
            let h = C(size = 5, Title = "x")
            let i = new C(5)
            let j = Uri("http://a")
            """,
            """
            initializer.object-to-empty: S(Title = "x") -> S() [once]
            initializer.object-to-empty: S(Title = "x", Size = 2) -> S() [once]
            initializer.object-to-empty: new S(Title = "x") -> new S() [once]
            argument.remove-optional: C(5) -> C() [once]
            argument.remove-optional: C(size = 5) -> C() [once]
            initializer.object-to-empty: C(5, Title = "x") -> C(5) [once]
            argument.remove-optional: C(5, Title = "x") -> C(Title = "x") [once]
            initializer.object-to-empty: C(size = 5, Title = "x") -> C(size = 5) [once]
            argument.remove-optional: C(size = 5, Title = "x") -> C(Title = "x") [once]
            argument.remove-optional: new C(5) -> new C() [once]
            """,
            "initializer.*", "argument.*", "culture.*");

    [Fact]
    public void Date_arithmetic_goes_the_other_way() =>
        FSharpCode.HasMutants(
            """
            module M
            open System
            let a (d: DateTime) = d.AddYears 1, d.AddMonths 1, d.AddDays 1.0, d.AddHours 1.0, d.AddMinutes 1.0
            let b (d: DateTime) = d.AddSeconds 1.0, d.AddMilliseconds 1.0, d.AddMicroseconds 1.0, d.AddTicks 1L
            let c (d: DateTimeOffset) (t: TimeSpan) = d.AddDays(1.0 + 2.0), d.Add t, d.Subtract t, d.Subtract d
            let e (d: DateOnly) (t: TimeOnly) (s: TimeSpan) = d.AddDays(1), t.AddHours(1.0), t.Add s
            let f (s: TimeSpan) = s.Add s, s.Subtract(s), s.Negate()
            let g (d: DateTime) (s: TimeSpan) = d.Add(s), d.Subtract(s), d.Subtract(d), d.AddDays(-1.0)
            let h (xs: ResizeArray<int>) = xs.Add 1
            let i (t: TimeOnly) = t.Add(TimeSpan.Zero, ref 1)
            let j (d: Decimal) = Decimal.Add(1M, 2M), Decimal.Subtract(1M, 2M)
            """,
            """
            time.add-negate: d.AddYears 1 -> d.AddYears(-1) as d.AddYears(-(1))
            time.add-negate: d.AddMonths 1 -> d.AddMonths(-1) as d.AddMonths(-(1))
            time.add-negate: d.AddDays 1.0 -> d.AddDays(-1.0) as d.AddDays(-(1.0))
            time.add-negate: d.AddHours 1.0 -> d.AddHours(-1.0) as d.AddHours(-(1.0))
            time.add-negate: d.AddMinutes 1.0 -> d.AddMinutes(-1.0) as d.AddMinutes(-(1.0))
            time.add-negate: d.AddSeconds 1.0 -> d.AddSeconds(-1.0) as d.AddSeconds(-(1.0))
            time.add-negate: d.AddMilliseconds 1.0 -> d.AddMilliseconds(-1.0) as d.AddMilliseconds(-(1.0))
            time.add-negate: d.AddMicroseconds 1.0 -> d.AddMicroseconds(-1.0) as d.AddMicroseconds(-(1.0))
            time.add-negate: d.AddTicks 1L -> d.AddTicks(-1L) as d.AddTicks(-(1L))
            time.add-negate: d.AddDays(1.0 + 2.0) -> d.AddDays(-1.0 + 2.0) as d.AddDays(-(1.0 + 2.0))
            time.add-to-subtract: d.Add t -> d.Subtract t
            time.subtract-to-add: d.Subtract t -> d.Add t
            time.add-negate: d.AddDays(1) -> d.AddDays(-1) as d.AddDays(-(1))
            time.add-negate: t.AddHours(1.0) -> t.AddHours(-1.0) as t.AddHours(-(1.0))
            time.add-to-subtract: t.Add s -> t.Subtract s
            time.add-to-subtract: s.Add s -> s.Subtract s
            time.subtract-to-add: s.Subtract(s) -> s.Add(s)
            time.add-to-subtract: d.Add(s) -> d.Subtract(s)
            time.subtract-to-add: d.Subtract(s) -> d.Add(s)
            time.add-negate: d.AddDays(-1.0) -> d.AddDays(--1.0) as d.AddDays(-(-1.0))
            """,
            "time.*");

    [Fact]
    public void ConfigureAwait_of_tasks_goes_through_a_helper() =>
        FSharpCode.HasMutants(
            """
            module M
            open System.Threading.Tasks
            let a (t: Task) = t.ConfigureAwait(false)
            let b (t: Task<int>) = t.ConfigureAwait(true)
            let c (t: ValueTask) = t.ConfigureAwait false
            let d (t: ValueTask<int>) = (t).ConfigureAwait(false)
            let e (t: Task) (x: bool) = t.ConfigureAwait(x)
            let f (t: Task) = t.ConfigureAwait(ConfigureAwaitOptions.None)
            let g (t: Task) =
                t
                    .ConfigureAwait(false)
            type Own() =
                member _.ConfigureAwait(x: bool) = x
            let h (o: Own) = o.ConfigureAwait(true)
            let i (s: System.Collections.Generic.IAsyncEnumerable<int>) = s.ConfigureAwait(false)
            """,
            """
            async.configure-await-capture: t.ConfigureAwait(false) -> global.MutateNet.Runtime.MutantAwait.ResumeOnCapturedContext(t)
            async.configure-await-release: t.ConfigureAwait(true) -> global.MutateNet.Runtime.MutantAwait.ResumeOffCapturedContext(t)
            async.configure-await-capture: t.ConfigureAwait false -> global.MutateNet.Runtime.MutantAwait.ResumeOnCapturedContext(t)
            async.configure-await-capture: (t).ConfigureAwait(false) -> global.MutateNet.Runtime.MutantAwait.ResumeOnCapturedContext((t))
            async.configure-await-capture: t\n        .ConfigureAwait(false) -> global.MutateNet.Runtime.MutantAwait.ResumeOnCapturedContext(t)
            """,
            "async.*", "bool.*");

    [Fact]
    public void Without_types_a_constructor_call_keeps_its_arguments() =>
        FSharpCode.HasMutantsWithoutTypes(
            """
            module M
            let a () = new System.Text.StringBuilder("a", 16)
            """,
            "",
            "ctor.*", "call.*", "argument.*");

    [Fact]
    public void An_item_compared_in_an_argument_is_not_a_named_argument() =>
        FSharpCode.HasMutants(
            """
            module M
            let a (xs: int[]) = System.Convert.ToString(xs.[0] = 1)
            """,
            "eq.eq-to-ne: xs.[0] = 1 -> xs.[0] <> 1 as (xs.[0]) <> (1)",
            "eq.eq-to-ne");

    [Fact]
    public void WhenAll_and_WhenAny_called_and_piped_into() =>
        FSharpCode.HasMutants(
            """
            module M
            open System.Threading.Tasks
            let a (t: Task) (u: Task<int>) = Task.WhenAll(t, u)
            let b (ts: Task<int> list) =
                ts
                |> Seq.map id
                |> Task.WhenAll
                |> Async.AwaitTask
            let c (ts: Task[]) = Task.WhenAny ts
            type Own() =
                member _.WhenAll(ts: Task[]) = ts
            let d (o: Own) (ts: Task[]) = o.WhenAll ts
            """,
            """
            async.whenall-to-whenany: Task.WhenAll(t, u) -> Task.WhenAny(t, u) as global.MutateNet.Runtime.MutantParallel.WhenFirst(t, u)
            async.whenall-to-whenany: ts\n    |> Seq.map id\n    |> Task.WhenAll -> ts\n    |> Seq.map id\n    |> Task.WhenAny as ts\n    |> Seq.map id\n    |> global.MutateNet.Runtime.MutantParallel.WhenFirst
            async.whenany-to-whenall: Task.WhenAny ts -> Task.WhenAll ts as global.MutateNet.Runtime.MutantParallel.WhenLast ts
            """,
            "async.*");

    [Fact]
    public void Parallel_loops() =>
        FSharpCode.HasMutants(
            """
            module M
            open System.Collections.Concurrent
            open System.Threading
            open System.Threading.Tasks
            let a (xs: int list) = Parallel.ForEach(xs, fun x -> ignore x)
            let b (xs: Partitioner<int>) (o: ParallelOptions) = Parallel.ForEach(xs, o, fun x -> ignore x)
            let c (xs: int[]) (t: CancellationToken) = Parallel.ForEachAsync(xs, t, fun x _ -> ValueTask.CompletedTask)
            let d (xs: int list) = Parallel.ForEach(source = xs, body = fun x -> ignore x)
            let e (xs: int list) = Parallel.ForEach(xs, body = fun x -> ignore x)
            """,
            """
            parallel.first-item-only: Parallel.ForEach(xs, fun x -> ignore x) -> Parallel.ForEach(Seq.truncate 1 (xs), fun x -> ignore x) as Parallel.ForEach(global.MutateNet.Runtime.MutantParallel.FirstItem(xs), fun x -> ignore x)
            parallel.one-at-a-time: Parallel.ForEach(xs, fun x -> ignore x) -> Parallel.ForEach(xs, ParallelOptions(MaxDegreeOfParallelism = 1), fun x -> ignore x) as Parallel.ForEach(xs, global.MutateNet.Runtime.MutantParallel.OneAtATimeUntil(System.Threading.CancellationToken.None), fun x -> ignore x)
            parallel.one-at-a-time: Parallel.ForEach(xs, o, fun x -> ignore x) -> Parallel.ForEach(xs, ParallelOptions(MaxDegreeOfParallelism = 1), fun x -> ignore x) as Parallel.ForEach(xs, global.MutateNet.Runtime.MutantParallel.OneAtATime(o), fun x -> ignore x)
            parallel.first-item-only: Parallel.ForEachAsync(xs, t, fun x _ -> ValueTask.CompletedTask) -> Parallel.ForEachAsync(Seq.truncate 1 (xs), t, fun x _ -> ValueTask.CompletedTask) as Parallel.ForEachAsync(global.MutateNet.Runtime.MutantParallel.FirstItem(xs), t, fun x _ -> ValueTask.CompletedTask)
            parallel.one-at-a-time: Parallel.ForEachAsync(xs, t, fun x _ -> ValueTask.CompletedTask) -> Parallel.ForEachAsync(xs, ParallelOptions(MaxDegreeOfParallelism = 1), fun x _ -> ValueTask.CompletedTask) as Parallel.ForEachAsync(xs, global.MutateNet.Runtime.MutantParallel.OneAtATimeUntil(t), fun x _ -> ValueTask.CompletedTask)
            parallel.ignore-failures: Parallel.ForEachAsync(xs, t, fun x _ -> ValueTask.CompletedTask) -> Parallel.ForEachAsync(xs, t, fun x _ -> ValueTask.CompletedTask) (* exceptions ignored *) as Parallel.ForEachAsync(xs, t, fun x _ -> ValueTask.CompletedTask) |> global.MutateNet.Runtime.MutantParallel.IgnoreFailures
            """,
            "parallel.*");

    [Fact]
    public void Specific_exceptions_become_plain_ones() =>
        FSharpCode.HasMutants(
            """
            module M
            open System
            type Fault(message: string) =
                inherit Exception(message)
            let a () = raise (ArgumentException "x")
            let b () = raise (ArgumentException("x", "y"))
            let c () = raise (new InvalidOperationException("x"))
            let d () = raise (InvalidOperationException())
            let e () = raise (Exception "x")
            let e2 () = raise (exn "x")
            let f () = raise (Fault "x")
            let g (m: string) = raise (InvalidOperationException m)
            let h (m: int) = raise (InvalidOperationException(string m))
            let i (inner: exn) = raise (AggregateException(inner))
            let j (e: exn) = raise e
            let k () = invalidOp "x"
            let l () = invalidArg "a" "b"
            let m (x: string) = nullArg (nameof x)
            let n () = raise <| ArgumentException "x"
            let o () = raise (ArgumentException(paramName = "p", message = "x"))
            let p () = raise (InvalidOperationException $"x {1}")
            let q () = failwith "x"
            let r (e: exn) = raise (InvalidOperationException e.Message)
            let s () = raise ((ArgumentException "x"))
            let t () = invalidArg "a"
            """,
            """
            exception.to-base: raise (ArgumentException "x") -> raise (System.Exception("x"))
            exception.to-base: raise (ArgumentException("x", "y")) -> raise (System.Exception("x"))
            exception.to-base: raise (new InvalidOperationException("x")) -> raise (System.Exception("x"))
            exception.to-base: raise (InvalidOperationException()) -> raise (System.Exception())
            exception.to-base: raise (InvalidOperationException m) -> raise (System.Exception(m))
            exception.to-base: raise (InvalidOperationException(string m)) -> raise (System.Exception(string m))
            exception.to-base: raise (AggregateException(inner)) -> raise (System.Exception())
            exception.to-base: invalidOp "x" -> failwith "x"
            exception.to-base: invalidArg "a" "b" -> failwith "b"
            exception.to-base: nullArg (nameof x) -> failwith (nameof x)
            exception.to-base: raise (ArgumentException(paramName = "p", message = "x")) -> raise (System.Exception())
            exception.to-base: raise (InvalidOperationException $"x {1}") -> raise (System.Exception($"x {1}"))
            exception.to-base: raise (InvalidOperationException e.Message) -> raise (System.Exception(e.Message))
            exception.to-base: raise ((ArgumentException "x")) -> raise (System.Exception("x"))
            """,
            "exception.*");

    [Fact]
    public void Patterns_of_regular_expressions_are_mutated() =>
        FSharpCode.HasMutants(
            """"
            module M
            open System.Text.RegularExpressions
            let a = Regex "^a"
            let b = new Regex("a+\"$", RegexOptions.IgnoreCase)
            let c (s: string) = Regex.IsMatch(s, "\\d")
            let d (s: string) = Regex.Replace(s, "^a", "^b")
            let e (o: RegexOptions) = Regex("^a", o)
            let f = Regex("a # ^b", RegexOptions.IgnorePatternWhitespace ||| RegexOptions.Compiled)
            let f2 = Regex("a # ^b", (RegexOptions.Compiled ||| RegexOptions.IgnorePatternWhitespace))
            let g = Regex("^a", options = RegexOptions.None)
            let h = Regex(options = RegexOptions.None, pattern = "^a")
            let i (s: string) = Regex(s)
            let j (r: Regex) = r.IsMatch "^a"
            let k = Regex.Escape "^a"
            let l (s: string) = $"""{Regex.IsMatch(s, "^a")}"""
            let m = Regex("^a", RegexOptions.None &&& RegexOptions.Compiled)
            let n = System.Text.StringBuilder("^a")
            """",
            """"
            regex.anchor-removal: "^a" -> @"a" [once]
            regex.quantifier-removal: "a+\"$" -> @"a""$" [once]
            regex.quantifier-to-lazy: "a+\"$" -> @"a+?""$" [once]
            regex.quantifier-quantity: "a+\"$" -> @"a{0,}""$" [once]
            regex.quantifier-quantity: "a+\"$" -> @"a{2,}""$" [once]
            regex.anchor-removal: "a+\"$" -> @"a+""" [once]
            regex.shorthand-negation: "\\d" -> @"\D"
            regex.shorthand-nullification: "\\d" -> @"d"
            regex.shorthand-to-any: "\\d" -> @"[\d\D]"
            regex.anchor-removal: "^a" -> @"a"
            regex.anchor-removal: "^a" -> @"a" [once]
            regex.anchor-removal: "^a" -> @"a" [once]
            """",
            "regex.*");

    [Fact]
    public void Queries_quotations_and_expression_trees_stay() =>
        FSharpCode.HasMutants(
            """
            module M
            open System.Linq
            let a (xs: IQueryable<int>) = xs.Where(fun x -> x > 5).OrderBy(fun x -> x + 1).First()
            let b (xs: int list) = xs.Where(fun x -> x > 5)
            let c = query { for x in [ 1 ] do where (x > 1) }
            let d = <@ 1 + 2 @>
            let e = <@@ 1 + 2 @@>
            """,
            """
            linq.first-to-last: xs.Where(fun x -> x > 5).OrderBy(fun x -> x + 1).First() -> xs.Where(fun x -> x > 5).OrderBy(fun x -> x + 1).Last()
            linq.first-to-firstordefault: xs.Where(fun x -> x > 5).OrderBy(fun x -> x + 1).First() -> xs.Where(fun x -> x > 5).OrderBy(fun x -> x + 1).FirstOrDefault()
            linq.orderby-to-orderbydescending: xs.Where(fun x -> x > 5).OrderBy(fun x -> x + 1) -> xs.Where(fun x -> x > 5).OrderByDescending(fun x -> x + 1)
            rel.gt-to-ge: x > 5 -> x >= 5 as (x) >= (5)
            rel.gt-to-le: x > 5 -> x <= 5 as (x) <= (5)
            rel.gt-to-lt: x > 5 -> x < 5 as (x) < (5)
            rel.gt-to-eq: x > 5 -> x = 5 as (x) = (5)
            rel.gt-to-ne: x > 5 -> x <> 5 as (x) <> (5)
            """,
            "rel.*", "arith.*", "linq.*");

    [Fact]
    public void Format_strings_stay_literals() =>
        FSharpCode.HasMutantsWithoutTypes(
            """
            module M
            let a w n =
                printf "a" n
                printfn "b" n
                sprintf "c" n
                eprintf "d" n
                eprintfn "e" n
                failwithf "f" n
                fprintf w "g" n
                fprintfn w "h" n
                bprintf w "i" n
                ksprintf w "j" n
                kprintf w "k" n
                kbprintf w n "l" n
                kfprintf w n "m" n
                Printf.printf "n" n
                print "o" n
                "p" |> printf
            """,
            """
            string.to-empty: "o" -> ""
            string.to-empty: "p" -> ""
            """,
            "string.*");

    [Fact]
    public void Named_and_curried_arguments_of_functions_and_methods_are_still_code() =>
        FSharpCode.HasMutants(
            """
            module M
            open System.Linq
            open System.Linq.Expressions
            let use' (e: Expression, n: int) = n
            let a = use'(null, 1 + 2)
            let b (q: IQueryable<int>) = q.Aggregate(0, fun a x -> a + x)
            let c (s: seq<int>) = s.Aggregate(0, fun a x -> a + x)
            """,
            """
            arith.plus-to-minus: 1 + 2 -> 1 - 2 as (1) - (2) [once]
            number.to-zero: 1 -> 0 [once]
            number.to-zero: 2 -> 0 [once]
            number.zero-to-one: 0 -> 1
            arith.plus-to-minus: a + x -> a - x as (a) - (x)
            """,
            "arith.*", "number.*");

    [Fact]
    public void A_provider_is_dropped_wherever_it_stands() =>
        FSharpCode.HasMutants(
            """
            module M
            open System
            let a (x: int) (c: IFormatProvider) = x.ToString c
            let b (x: int) (c: IFormatProvider) = x.ToString(provider = c, format = "N0")
            let c (c: IFormatProvider) = String.Format(c, "{0}{1}{2}{3}", 1, 2, 3, 4)
            let d (x: int) (c: IFormatProvider) = x.ToString("N0", c)
            """,
            """
            culture.remove-provider: x.ToString(provider = c, format = "N0") -> x.ToString(format = "N0")
            culture.remove-provider: String.Format(c, "{0}{1}{2}{3}", 1, 2, 3, 4) -> String.Format("{0}{1}{2}{3}", 1, 2, 3, 4)
            culture.remove-provider: x.ToString("N0", c) -> x.ToString("N0")
            """,
            "culture.*");

    [Fact]
    public void Properties_set_in_a_constructor_call_are_no_comparisons() =>
        FSharpCode.HasMutants(
            """
            module M
            type C(size: int) =
                member val Title = "" with get, set
                member _.Size = size
            type D(a: int, ?b: int) =
                member val Title = "" with get, set
                member _.Sum = a + defaultArg b 0
            let a = C(Title = "x", size = 5)
            let b = new C(5, Title = "x")
            let c = D(1, Title = "x")
            let d = D(1, 2, Title = "x")
            let e = D(1, b = 2)
            """,
            """
            initializer.object-to-empty: C(Title = "x", size = 5) -> C(size = 5) [once]
            initializer.object-to-empty: new C(5, Title = "x") -> new C(5) [once]
            initializer.object-to-empty: D(1, Title = "x") -> D(1) [once]
            initializer.object-to-empty: D(1, 2, Title = "x") -> D(1, 2) [once]
            argument.remove-optional: D(1, 2, Title = "x") -> D(1, Title = "x") [once]
            argument.remove-optional: D(1, b = 2) -> D(1) [once]
            """,
            "initializer.*", "argument.*", "eq.*", "rel.*");

    [Fact]
    public void Only_patterns_of_regular_expressions_are_mutated() =>
        FSharpCode.HasMutants(
            """
            module M
            open System.Text.RegularExpressions
            type T() =
                member _.F(pattern: string) = pattern
            let a (t: T) = t.F("^a")
            let b = Regex("^a", RegexOptions.IgnoreCase ||| RegexOptions.Compiled)
            let c = Regex("^a", RegexOptions.IgnoreCase ||| RegexOptions.IgnorePatternWhitespace)
            let d = Regex("^a", RegexOptions.IgnoreCase &&& RegexOptions.IgnorePatternWhitespace)
            let e = Regex(options = RegexOptions.None, pattern = "^a")
            """,
            """
            regex.anchor-removal: "^a" -> @"a" [once]
            regex.anchor-removal: "^a" -> @"a" [once]
            """,
            "regex.*");

    [Fact]
    public void The_receiver_of_ConfigureAwait_can_have_dots() =>
        FSharpCode.HasMutants(
            """
            module M
            open System.Threading.Tasks
            type Request = { Task: Task }
            let a (r: Request) = r.Task.ConfigureAwait(false)
            let b (r: Request) = task { do! r.Task.ConfigureAwait(true) }
            """,
            """
            async.configure-await-capture: r.Task.ConfigureAwait(false) -> global.MutateNet.Runtime.MutantAwait.ResumeOnCapturedContext(r.Task)
            async.configure-await-release: r.Task.ConfigureAwait(true) -> global.MutateNet.Runtime.MutantAwait.ResumeOffCapturedContext(r.Task)
            """,
            "async.*");

    [Fact]
    public void An_unknown_name_does_not_end_the_search_for_optional_arguments() =>
        FSharpCode.HasMutants(
            """
            module M
            type D(a: int, ?b: int, ?c: int) =
                member val Title = "" with get, set
                member _.Sum = a + defaultArg b 0 + defaultArg c 0
            let a = D(1, Title = "x", b = 2)
            let b = D(1, Title = "x", b = 2, c = 3)
            """,
            """
            argument.remove-optional: D(1, Title = "x", b = 2) -> D(1, Title = "x") [once]
            argument.remove-optional: D(1, Title = "x", b = 2, c = 3) -> D(1, Title = "x", c = 3) [once]
            argument.remove-optional: D(1, Title = "x", b = 2, c = 3) -> D(1, Title = "x", b = 2) [once]
            """,
            "argument.*");

    [Fact]
    public void What_the_checker_cannot_say_is_unknown()
    {
        Assert.Null(FSharpFunctionUse.Try<string>(() => throw new InvalidOperationException("Mutate.Missing is not resolved")));
        Assert.Equal("known", FSharpFunctionUse.Try(() => "known"));
    }

    /// <summary>Loops over what has no first item, with their options over two lines, and calls that only look like one.</summary>
    [Fact]
    public void Parallel_loops_with_other_arguments() =>
        FSharpCode.HasMutants(
            """
            module M
            open System.Collections.Generic
            open System.Threading
            open System.Threading.Tasks
            let stream (xs: IAsyncEnumerable<int>) = Parallel.ForEachAsync(xs, fun x _ -> ValueTask.CompletedTask)
            let options (xs: int list) =
                Parallel.ForEach(xs, ParallelOptions(
                    MaxDegreeOfParallelism = 2), fun x -> ignore x)
            let source () =
                Parallel.ForEach([ 1
                                   2 ], fun x -> ignore x)
            let settings (xs: int list) (o: ParallelOptions) = Parallel.ForEachAsync(xs, o, fun x _ -> ValueTask.CompletedTask)
            let counted () = Parallel.For(0, 3, fun x -> ignore x)
            let split (ts: Task[]) =
                Task
                    .WhenAll ts
            """,
            """
            parallel.first-item-only: Parallel.ForEachAsync(xs, fun x _ -> ValueTask.CompletedTask) -> Parallel.ForEachAsync(Seq.truncate 1 (xs), fun x _ -> ValueTask.CompletedTask) as Parallel.ForEachAsync(global.MutateNet.Runtime.MutantParallel.FirstItemAsync(xs), fun x _ -> ValueTask.CompletedTask)
            parallel.one-at-a-time: Parallel.ForEachAsync(xs, fun x _ -> ValueTask.CompletedTask) -> Parallel.ForEachAsync(xs, ParallelOptions(MaxDegreeOfParallelism = 1), fun x _ -> ValueTask.CompletedTask) as Parallel.ForEachAsync(xs, global.MutateNet.Runtime.MutantParallel.OneAtATimeUntil(System.Threading.CancellationToken.None), fun x _ -> ValueTask.CompletedTask)
            parallel.ignore-failures: Parallel.ForEachAsync(xs, fun x _ -> ValueTask.CompletedTask) -> Parallel.ForEachAsync(xs, fun x _ -> ValueTask.CompletedTask) (* exceptions ignored *) as Parallel.ForEachAsync(xs, fun x _ -> ValueTask.CompletedTask) |> global.MutateNet.Runtime.MutantParallel.IgnoreFailures
            parallel.first-item-only: Parallel.ForEach(xs, ParallelOptions(\n        MaxDegreeOfParallelism = 2), fun x -> ignore x) -> Parallel.ForEach(Seq.truncate 1 (xs), ParallelOptions(\n        MaxDegreeOfParallelism = 2), fun x -> ignore x) as Parallel.ForEach(global.MutateNet.Runtime.MutantParallel.FirstItem(xs), ParallelOptions(\n        MaxDegreeOfParallelism = 2), fun x -> ignore x)
            parallel.one-at-a-time: Parallel.ForEach([ 1\n                       2 ], fun x -> ignore x) -> Parallel.ForEach([ 1\n                       2 ], ParallelOptions(MaxDegreeOfParallelism = 1), fun x -> ignore x) as Parallel.ForEach([ 1\n                       2 ], global.MutateNet.Runtime.MutantParallel.OneAtATimeUntil(System.Threading.CancellationToken.None), fun x -> ignore x)
            parallel.first-item-only: Parallel.ForEachAsync(xs, o, fun x _ -> ValueTask.CompletedTask) -> Parallel.ForEachAsync(Seq.truncate 1 (xs), o, fun x _ -> ValueTask.CompletedTask) as Parallel.ForEachAsync(global.MutateNet.Runtime.MutantParallel.FirstItem(xs), o, fun x _ -> ValueTask.CompletedTask)
            parallel.one-at-a-time: Parallel.ForEachAsync(xs, o, fun x _ -> ValueTask.CompletedTask) -> Parallel.ForEachAsync(xs, ParallelOptions(MaxDegreeOfParallelism = 1), fun x _ -> ValueTask.CompletedTask) as Parallel.ForEachAsync(xs, global.MutateNet.Runtime.MutantParallel.OneAtATime(o), fun x _ -> ValueTask.CompletedTask)
            parallel.ignore-failures: Parallel.ForEachAsync(xs, o, fun x _ -> ValueTask.CompletedTask) -> Parallel.ForEachAsync(xs, o, fun x _ -> ValueTask.CompletedTask) (* exceptions ignored *) as Parallel.ForEachAsync(xs, o, fun x _ -> ValueTask.CompletedTask) |> global.MutateNet.Runtime.MutantParallel.IgnoreFailures
            """,
            "parallel.*", "async.*");

    /// <summary>The code of a query becomes an expression tree; other computations are code like any.</summary>
    [Fact]
    public void Only_a_query_is_left_as_it_is() =>
        FSharpCode.HasMutants(
            """
            module M
            open System.Linq
            let asked (xs: IQueryable<int>) = query { for x in xs do where (x > 1) }
            let listed (xs: int list) = seq { for x in xs do if x > 2 then yield x }
            let made (x: int) = async { return x > 3 }
            """,
            """
            rel.gt-to-ge: x > 2 -> x >= 2 as (x) >= (2)
            rel.gt-to-ge: x > 3 -> x >= 3 as (x) >= (3)
            """,
            "rel.gt-to-ge");
}
