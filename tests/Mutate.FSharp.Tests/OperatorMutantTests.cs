namespace MutateNet.FSharp.Tests;

/// <summary>Operators, conditions, literals and collections: every mutant of small sources.</summary>
public sealed class OperatorMutantTests
{
    [Fact]
    public void Every_binary_operator_becomes_its_counterparts() =>
        FSharpCode.HasMutants(
            """
            module M
            let add (a: int) b = a + b
            let subtract (a: int) b = a - b
            let multiply (a: int) b = a * b
            let divide (a: int) b = a / b
            let modulus (a: int) b = a % b
            let less (a: int) b = a < b
            let atMost (a: int) b = a <= b
            let more (a: int) b = a > b
            let atLeast (a: int) b = a >= b
            let same (a: int) b = a = b
            let other (a: int) b = a <> b
            let both a b = a && b
            let either a b = a || b
            let maskAnd (a: int) b = a &&& b
            let maskOr (a: int) b = a ||| b
            let maskXor (a: int) b = a ^^^ b
            let left (a: int) b = a <<< b
            let right (a: int) b = a >>> b
            """,
            """
            return.default: a + b -> Unchecked.defaultof<_>
            arith.plus-to-minus: a + b -> a - b as (a) - (b)
            return.default: a - b -> Unchecked.defaultof<_>
            arith.minus-to-plus: a - b -> a + b as (a) + (b)
            return.default: a * b -> Unchecked.defaultof<_>
            arith.mul-to-div: a * b -> a / b as (a) / (b)
            return.default: a / b -> Unchecked.defaultof<_>
            arith.div-to-mul: a / b -> a * b as (a) * (b)
            return.default: a % b -> Unchecked.defaultof<_>
            arith.mod-to-mul: a % b -> a * b as (a) * (b)
            return.default: a < b -> false
            rel.lt-to-le: a < b -> a <= b as (a) <= (b)
            rel.lt-to-ge: a < b -> a >= b as (a) >= (b)
            rel.lt-to-gt: a < b -> a > b as (a) > (b)
            rel.lt-to-eq: a < b -> a = b as (a) = (b)
            rel.lt-to-ne: a < b -> a <> b as (a) <> (b)
            return.default: a <= b -> false
            rel.le-to-lt: a <= b -> a < b as (a) < (b)
            rel.le-to-gt: a <= b -> a > b as (a) > (b)
            rel.le-to-ge: a <= b -> a >= b as (a) >= (b)
            rel.le-to-eq: a <= b -> a = b as (a) = (b)
            rel.le-to-ne: a <= b -> a <> b as (a) <> (b)
            return.default: a > b -> false
            rel.gt-to-ge: a > b -> a >= b as (a) >= (b)
            rel.gt-to-le: a > b -> a <= b as (a) <= (b)
            rel.gt-to-lt: a > b -> a < b as (a) < (b)
            rel.gt-to-eq: a > b -> a = b as (a) = (b)
            rel.gt-to-ne: a > b -> a <> b as (a) <> (b)
            return.default: a >= b -> false
            rel.ge-to-gt: a >= b -> a > b as (a) > (b)
            rel.ge-to-lt: a >= b -> a < b as (a) < (b)
            rel.ge-to-le: a >= b -> a <= b as (a) <= (b)
            rel.ge-to-eq: a >= b -> a = b as (a) = (b)
            rel.ge-to-ne: a >= b -> a <> b as (a) <> (b)
            return.default: a = b -> false
            eq.eq-to-ne: a = b -> a <> b as (a) <> (b)
            eq.eq-to-lt: a = b -> a < b as (a) < (b)
            eq.eq-to-le: a = b -> a <= b as (a) <= (b)
            eq.eq-to-gt: a = b -> a > b as (a) > (b)
            eq.eq-to-ge: a = b -> a >= b as (a) >= (b)
            return.default: a <> b -> false
            eq.ne-to-eq: a <> b -> a = b as (a) = (b)
            eq.ne-to-lt: a <> b -> a < b as (a) < (b)
            eq.ne-to-le: a <> b -> a <= b as (a) <= (b)
            eq.ne-to-gt: a <> b -> a > b as (a) > (b)
            eq.ne-to-ge: a <> b -> a >= b as (a) >= (b)
            return.default: a && b -> false
            logic.and-to-or: a && b -> a || b as (a) || (b)
            return.default: a || b -> false
            logic.or-to-and: a || b -> a && b as (a) && (b)
            return.default: a &&& b -> Unchecked.defaultof<_>
            bit.and-to-or: a &&& b -> a ||| b as (a) ||| (b)
            return.default: a ||| b -> Unchecked.defaultof<_>
            bit.or-to-and: a ||| b -> a &&& b as (a) &&& (b)
            return.default: a ^^^ b -> Unchecked.defaultof<_>
            bit.xor-to-and: a ^^^ b -> a &&& b as (a) &&& (b)
            bit.xor-to-not: a ^^^ b -> ~~~(a ^^^ b)
            return.default: a <<< b -> Unchecked.defaultof<_>
            bit.shl-to-shr: a <<< b -> a >>> b as (a) >>> (b)
            return.default: a >>> b -> Unchecked.defaultof<_>
            bit.shr-to-shl: a >>> b -> a <<< b as (a) <<< (b)
            """);

    [Fact]
    public void Other_operators_stay() =>
        FSharpCode.HasMutants(
            """
            module M
            let join (a: int list) b = a @ b
            let piped (a: int) f = a |> f
            let composed (f: int -> int) g = f >> g
            let sum (xs: int list) = List.fold (+) 1 xs
            let three = (+) 1 2
            let (+.) (a: int) (b: int) = a
            let custom a b = a +. b
            """,
            """
            return.empty-collection: a @ b -> []
            return.default: a |> f -> Unchecked.defaultof<_>
            return.default: List.fold (+) 1 xs -> Unchecked.defaultof<_>
            number.to-zero: 1 -> 0
            constant.increment: 1 -> 2
            constant.negate: 1 -> -1 as (-1)
            number.to-zero: 1 -> 0 [once]
            constant.increment: 1 -> 2 [once]
            constant.negate: 1 -> -1 as (-1) [once]
            number.to-zero: 2 -> 0 [once]
            constant.increment: 2 -> 3 [once]
            constant.negate: 2 -> -2 as (-2) [once]
            return.default: a -> Unchecked.defaultof<_>
            return.default: a +. b -> Unchecked.defaultof<_>
            """);

    [Fact]
    public void Text_that_looks_like_a_string_is_not_subtracted() =>
        FSharpCode.HasMutantsWithoutTypes(
            """
            module M
            let a1 b = "a" + b
            let a2 b = b + "a"
            let a3 b = $"a" + b
            let a4 b = ("a") + b
            let a5 b = ("a" : string) + b
            let a6 b c = b + "x" + c
            let a7 b c = b + string c
            let a8 b c = sprintf "%d" b + c
            let a9 b c = nameof b + c
            let b1 b c = b + Text.string c
            let c1 b c = b + c
            let c2 b c = string b * c
            let c3 b c = other b + c
            let c4 b c = (b : int) + c
            let c6 b c = "a".Length + c
            let c7 b c = (b - "x") + c
            let c8 b = string >> b + b
            """,
            """
            arith.plus-to-minus: b + c -> b - c as (b) - (c)
            arith.mul-to-div: string b * c -> string b / c as (string b) / (c)
            arith.plus-to-minus: other b + c -> other b - c as (other b) - (c)
            arith.plus-to-minus: (b : int) + c -> (b : int) - c as ((b : int)) - (c)
            arith.plus-to-minus: "a".Length + c -> "a".Length - c as ("a".Length) - (c)
            arith.plus-to-minus: (b - "x") + c -> (b - "x") - c as ((b - "x")) - (c)
            arith.minus-to-plus: b - "x" -> b + "x" as (b) + ("x")
            arith.plus-to-minus: b + b -> b - b as (b) - (b)
            """,
            "arith.*");

    [Fact]
    public void Values_the_checker_knows_as_strings_are_not_subtracted() =>
        FSharpCode.HasMutants(
            """
            module M
            let join (a: string) b = a + b
            let joinAll (a: string) b c = a + b + c
            """,
            "",
            "arith.*");

    [Fact]
    public void Products_and_quotients_of_units_of_measure_stay() =>
        FSharpCode.HasMutants(
            """
            module M
            [<Measure>] type m
            let area (a: float<m>) (b: float<m>) = a * b
            let scaled (a: float) (b: float<m>) = a * b
            let scaledBy (a: float<m>) (b: float) = a * b
            let ratio (a: float<m>) (b: float<m>) = a / b
            let perUnit (a: float) (b: float<m>) = a / b
            let rest (a: float<m>) (b: float<m>) = a % b
            let generic (a: float<'u>) (b: float<'u>) = a * b
            let length (a: float<m>) (b: float<m>) = a + b
            let shorter (a: float<m>) (b: float<m>) = a - b
            let plain (a: float) (b: float) = a * b
            """,
            """
            arith.plus-to-minus: a + b -> a - b as (a) - (b)
            arith.minus-to-plus: a - b -> a + b as (a) + (b)
            arith.mul-to-div: a * b -> a / b as (a) / (b)
            """,
            "arith.*");

    [Fact]
    public void Two_dates_have_a_difference_and_no_sum() =>
        FSharpCode.HasMutants(
            """
            module M
            open System
            let between (a: DateTime) (b: DateTime) = a - b
            let betweenOffsets (a: DateTimeOffset) (b: DateTimeOffset) = a - b
            let before (a: DateTime) (b: TimeSpan) = a - b
            let beforeOffset (a: DateTimeOffset) (b: TimeSpan) = a - b
            let shorter (a: TimeSpan) (b: TimeSpan) = a - b
            let after (a: DateTime) (b: TimeSpan) = a + b
            """,
            """
            arith.minus-to-plus: a - b -> a + b as (a) + (b)
            arith.minus-to-plus: a - b -> a + b as (a) + (b)
            arith.minus-to-plus: a - b -> a + b as (a) + (b)
            arith.plus-to-minus: a + b -> a - b as (a) - (b)
            """,
            "arith.*");

    [Fact]
    public void Equality_becomes_an_order_only_for_values_that_have_one() =>
        FSharpCode.HasMutants(
            """
            module M
            type Color = Red = 0 | Green = 1
            type Shape = Circle | Square
            [<Measure>] type m
            let enums (a: Color) b = a = b
            let cases (a: Shape) b = a = b
            let texts (a: string) b = a <> b
            let nulls (a: string) = a = null
            let measured (a: float<m>) b = a = b
            let lists (a: int list) b = a = b
            let generic a b = a = b
            let tuples (a: int * int) b = a = b
            """,
            """
            eq.eq-to-ne: a = b -> a <> b as (a) <> (b)
            eq.eq-to-lt: a = b -> a < b as (a) < (b)
            eq.eq-to-le: a = b -> a <= b as (a) <= (b)
            eq.eq-to-gt: a = b -> a > b as (a) > (b)
            eq.eq-to-ge: a = b -> a >= b as (a) >= (b)
            eq.eq-to-ne: a = b -> a <> b as (a) <> (b)
            eq.ne-to-eq: a <> b -> a = b as (a) = (b)
            eq.eq-to-ne: a = null -> a <> null as (a) <> (null)
            eq.eq-to-ne: a = b -> a <> b as (a) <> (b)
            eq.eq-to-ne: a = b -> a <> b as (a) <> (b)
            eq.eq-to-ne: a = b -> a <> b as (a) <> (b)
            eq.eq-to-ne: a = b -> a <> b as (a) <> (b)
            """,
            "eq.*", "rel.*");

    [Fact]
    public void An_operator_over_several_lines_is_changed_in_place() =>
        FSharpCode.HasMutants(
            """
            module M
            let f (a: int) b =
                a
                + b
            let g (a: int) b =
                a > 1
                && b > 2
            let x (a: int) b =
                a
                ^^^ b
            let brackets (a: int) b = (a +
                                       b)
            """,
            """
            arith.plus-to-minus: a\n    + b -> a\n    - b
            logic.and-to-or: a > 1\n    && b > 2 -> a > 1\n    || b > 2
            rel.gt-to-ge: a > 1 -> a >= 1 as (a) >= (1)
            rel.gt-to-le: a > 1 -> a <= 1 as (a) <= (1)
            rel.gt-to-lt: a > 1 -> a < 1 as (a) < (1)
            rel.gt-to-eq: a > 1 -> a = 1 as (a) = (1)
            rel.gt-to-ne: a > 1 -> a <> 1 as (a) <> (1)
            rel.gt-to-ge: b > 2 -> b >= 2 as (b) >= (2)
            rel.gt-to-le: b > 2 -> b <= 2 as (b) <= (2)
            rel.gt-to-lt: b > 2 -> b < 2 as (b) < (2)
            rel.gt-to-eq: b > 2 -> b = 2 as (b) = (2)
            rel.gt-to-ne: b > 2 -> b <> 2 as (b) <> (2)
            bit.xor-to-and: a\n    ^^^ b -> a\n    &&& b
            bit.xor-to-not: a\n    ^^^ b -> ~~~(a\n    ^^^ b)
            arith.plus-to-minus: a +\n                           b -> a -\n                           b
            """,
            "arith.*", "logic.*", "rel.*", "bit.*");

    [Fact]
    public void Prefix_operators_and_not_are_removed() =>
        FSharpCode.HasMutants(
            """
            module M
            let negate (x: int) = -x
            let negateSum (x: int) = -(x + 1)
            let plus (x: int) = +x
            let flip (x: int) = ~~~x
            let plusCall (x: int) = +(abs x)
            let isNot a = not a
            let isNotBoth a b = not (a && b)
            let isNotCall f (a: int) = not (f a)
            let negateFloat (x: float) = -x * 2.0
            let byName xs = List.map not xs
            let doubled x = not <| x
            """,
            """
            return.default: -x -> Unchecked.defaultof<_>
            unary.remove-negate: -x -> x as (x)
            return.default: -(x + 1) -> Unchecked.defaultof<_>
            unary.remove-negate: -(x + 1) -> (x + 1) as ((x + 1))
            arith.plus-to-minus: x + 1 -> x - 1 as (x) - (1)
            return.default: +x -> Unchecked.defaultof<_>
            unary.plus-to-minus: +x -> -x as -(x)
            return.default: ~~~x -> Unchecked.defaultof<_>
            unary.remove-bitwise-not: ~~~x -> x as (x)
            return.default: +(abs x) -> Unchecked.defaultof<_>
            unary.plus-to-minus: +(abs x) -> -(abs x) as -((abs x))
            return.default: not a -> false
            logic.remove-not: not a -> a as (a)
            return.default: not (a && b) -> false
            logic.remove-not: not (a && b) -> (a && b) as ((a && b))
            logic.and-to-or: a && b -> a || b as (a) || (b)
            return.default: not (f a) -> false
            logic.remove-not: not (f a) -> (f a) as ((f a))
            return.default: -x * 2.0 -> Unchecked.defaultof<_>
            arith.mul-to-div: -x * 2.0 -> -x / 2.0 as (-x) / (2.0)
            unary.remove-negate: -x -> x as (x)
            return.empty-collection: List.map not xs -> []
            return.default: not <| x -> false
            """,
            "!number.*", "!constant.*");

    [Fact]
    public void Conditions_become_true_false_and_their_opposite() =>
        FSharpCode.HasMutants(
            """
            module M
            let f a b = if a then 1 elif b > 1 then 2 else 3
            let always () = if true then 1 else 2
            let never () = if (false) then 1 else 2
            let isNot a = if not a then 1 else 2
            let isNot2 a = if (not a) then 1 else 2
            let isNot3 a = if (not) a then 1 else 2
            let loop (a: bool) = while a do ()
            let endless () = while true do ()
            let long (a: bool) b =
                if a
                   && b then 1 else 2
            let nested a b c = if (if a then b else c) then 1 else 2
            """,
            """
            conditional.to-true: a -> true
            conditional.to-false: a -> false
            conditional.negate: a -> not (a)
            conditional.to-true: b > 1 -> true
            conditional.to-false: b > 1 -> false
            conditional.negate: b > 1 -> not (b > 1)
            conditional.to-true: not a -> true
            conditional.to-false: not a -> false
            logic.remove-not: not a -> a as (a)
            conditional.to-true: (not a) -> true
            conditional.to-false: (not a) -> false
            logic.remove-not: not a -> a as (a)
            conditional.to-true: (not) a -> true
            conditional.to-false: (not) a -> false
            conditional.negate: (not) a -> not ((not) a)
            conditional.to-true: a -> true
            conditional.to-false: a -> false
            conditional.negate: a -> not (a)
            conditional.to-true: a\n       && b -> true
            conditional.to-false: a\n       && b -> false
            conditional.negate: a\n       && b -> not (a\n       && b)
            logic.and-to-or: a\n       && b -> a\n       || b
            conditional.to-true: (if a then b else c) -> true
            conditional.to-false: (if a then b else c) -> false
            conditional.negate: (if a then b else c) -> not ((if a then b else c))
            conditional.to-true: a -> true
            conditional.to-false: a -> false
            conditional.negate: a -> not (a)
            """,
            "conditional.*", "logic.*");

    [Fact]
    public void Collection_expressions_become_empty_or_get_one_item() =>
        FSharpCode.HasMutants(
            """
            module M
            let l0: int list = []
            let a0: int[] = [||]
            let l1 = [ 1; 2 ]
            let a1 = [| 1; 2 |]
            let l2 = [ 1 .. 3 ]
            let a2 = [| 1 .. 3 |]
            let l3 = [ for x in 1 .. 3 -> x ]
            let a3 = [| for x in 1 .. 3 do yield x |]
            let index (a: int[]) = a[0]
            let slice (a: int[]) = a[1 .. 2]
            let index2 (a: int[]) i = a[i]
            let dotted (a: int[]) = a.[0]
            let argument f = f [ 1 ]
            let atomic f = f([ 1 ])
            let nested = [ [ 1 ]; [] ]
            let tupled = fst ([ 1 ], [| 2 |])
            let isEmpty (x: int list) = x = []
            """,
            """
            collection.empty-list-to-default: [] -> [ Unchecked.defaultof<_> ] [once]
            collection.empty-array-to-default: [||] -> [| Unchecked.defaultof<_> |] [once]
            collection.list-to-empty: [ 1; 2 ] -> [] [once]
            collection.array-to-empty: [| 1; 2 |] -> [||] [once]
            collection.list-to-empty: [ 1 .. 3 ] -> [] [once]
            collection.array-to-empty: [| 1 .. 3 |] -> [||] [once]
            collection.list-to-empty: [ for x in 1 .. 3 -> x ] -> [] [once]
            collection.array-to-empty: [| for x in 1 .. 3 do yield x |] -> [||] [once]
            collection.list-to-empty: [ 1 ] -> []
            collection.list-to-empty: [ 1 ] -> []
            collection.list-to-empty: [ [ 1 ]; [] ] -> [] [once]
            collection.list-to-empty: [ 1 ] -> [] [once]
            collection.empty-list-to-default: [] -> [ Unchecked.defaultof<_> ] [once]
            collection.list-to-empty: [ 1 ] -> [] [once]
            collection.array-to-empty: [| 2 |] -> [||] [once]
            collection.empty-list-to-default: [] -> [ Unchecked.defaultof<_> ]
            """,
            "collection.*");

    [Fact]
    public void Strings_are_emptied_and_empty_ones_filled() =>
        FSharpCode.HasMutants(
            """""""
            module M
            let regular = "text"
            let verbatim = @"C:\text"
            let triple = """say "x" """
            let empty = ""
            let emptyVerbatim = @""
            let emptyTriple = """"""
            let bytes = "abc"B
            let character = 'c'
            let two = "a" + "b"
            let interpolated n = $"a {n} b"
            let interpolatedEmpty = $""
            let verbatimInterpolated n = $@"a {n}"
            let hole f = $"""a {f "x"} {f ""} {1 + 2,10:N2} b"""
            let nestedHole f = $"""{f $"y"}"""
            """"""",
            """""""
            string.to-empty: "text" -> "" [once]
            string.to-empty: @"C:\text" -> "" [once]
            string.to-empty: """say "x" """ -> "" [once]
            string.empty-to-filled: "" -> "mutate.net" [once]
            string.empty-to-filled: @"" -> "mutate.net" [once]
            string.empty-to-filled: """""" -> "mutate.net" [once]
            string.to-empty: "a" -> "" [once]
            string.to-empty: "b" -> "" [once]
            string.interpolated-to-empty: $"a {n} b" -> ""
            string.interpolated-to-empty: $"" -> "" [once]
            string.interpolated-to-empty: $@"a {n}" -> ""
            string.interpolated-to-empty: $"""a {f "x"} {f ""} {1 + 2,10:N2} b""" -> ""
            string.interpolated-to-empty: $"""{f $"y"}""" -> ""
            """"""",
            "string.*");

    [Fact]
    public void Holes_of_interpolated_strings_are_code_without_quotes() =>
        FSharpCode.HasMutants(
            """
            module M
            let plain (n: int) = $"{n + 1}"
            let aligned (n: int) = $"{n + 1,10}"
            let tupled (n: int) = $"{(n + 1, n + 2)}"
            let collection (s: string) = $"{[ 1 ]} {s.Trim()} {s.StartsWith 'a'}"
            let fields = $"{System.String.Empty}"
            let after (n: int) = $"{n}" = "x"
            """,
            """
            arith.plus-to-minus: n + 1 -> n - 1 as (n) - (1)
            number.to-zero: 1 -> 0
            constant.increment: 1 -> 2
            constant.negate: 1 -> -1 as (-1)
            arith.plus-to-minus: n + 1 -> n - 1 as (n) - (1)
            number.to-zero: 1 -> 0
            constant.increment: 1 -> 2
            constant.negate: 1 -> -1 as (-1)
            arith.plus-to-minus: n + 1 -> n - 1 as (n) - (1)
            number.to-zero: 1 -> 0
            constant.increment: 1 -> 2
            constant.negate: 1 -> -1 as (-1)
            arith.plus-to-minus: n + 2 -> n - 2 as (n) - (2)
            number.to-zero: 2 -> 0
            constant.increment: 2 -> 3
            constant.negate: 2 -> -2 as (-2)
            collection.list-to-empty: [ 1 ] -> []
            number.to-zero: 1 -> 0
            constant.increment: 1 -> 2
            constant.negate: 1 -> -1 as (-1)
            return.default: $"{n}" = "x" -> false
            eq.eq-to-ne: $"{n}" = "x" -> $"{n}" <> "x" as ($"{n}") <> ("x")
            """,
            "!string.*");

    [Fact]
    public void Numbers_of_every_type_keep_it_and_stay_in_its_range() =>
        FSharpCode.HasMutants(
            """
            module M
            let i = 5
            let i0 = 0
            let hex = 0x10
            let n = -1
            let least = -2147483648
            let most = 2147483647
            let l = 5L
            let l0 = 0L
            let lLeast = -9223372036854775808L
            let lMost = 9223372036854775807L
            let y = 5y
            let yLeast = -128y
            let yMost = 127y
            let s = 5s
            let sLeast = -32768s
            let sMost = 32767s
            let uy = 5uy
            let uyMost = 255uy
            let us = 5us
            let usMost = 65535us
            let u = 5u
            let uMost = 4294967295u
            let ul = 5UL
            let ulMost = 18446744073709551615UL
            let big = 5I
            let native = 5n
            """,
            """
            number.to-zero: 5 -> 0 [once]
            constant.increment: 5 -> 6 [once]
            constant.negate: 5 -> -5 as (-5) [once]
            number.zero-to-one: 0 -> 1 [once]
            number.to-zero: 0x10 -> 0 [once]
            constant.increment: 0x10 -> 17 [once]
            constant.negate: 0x10 -> -0x10 as (-0x10) [once]
            number.to-zero: -1 -> 0 [once]
            constant.increment: -1 -> 0 [once]
            unary.remove-negate: -1 -> 1 [once]
            number.to-zero: -2147483648 -> 0 [once]
            constant.increment: -2147483648 -> -2147483647 as (-2147483647) [once]
            number.to-zero: 2147483647 -> 0 [once]
            constant.negate: 2147483647 -> -2147483647 as (-2147483647) [once]
            number.to-zero: 5L -> 0L [once]
            constant.increment: 5L -> 6L [once]
            constant.negate: 5L -> -5L as (-5L) [once]
            number.zero-to-one: 0L -> 1L [once]
            number.to-zero: -9223372036854775808L -> 0L [once]
            constant.increment: -9223372036854775808L -> -9223372036854775807L as (-9223372036854775807L) [once]
            number.to-zero: 9223372036854775807L -> 0L [once]
            constant.negate: 9223372036854775807L -> -9223372036854775807L as (-9223372036854775807L) [once]
            number.to-zero: 5y -> 0y [once]
            constant.increment: 5y -> 6y [once]
            constant.negate: 5y -> -5y as (-5y) [once]
            number.to-zero: -128y -> 0y [once]
            constant.increment: -128y -> -127y as (-127y) [once]
            number.to-zero: 127y -> 0y [once]
            constant.negate: 127y -> -127y as (-127y) [once]
            number.to-zero: 5s -> 0s [once]
            constant.increment: 5s -> 6s [once]
            constant.negate: 5s -> -5s as (-5s) [once]
            number.to-zero: -32768s -> 0s [once]
            constant.increment: -32768s -> -32767s as (-32767s) [once]
            number.to-zero: 32767s -> 0s [once]
            constant.negate: 32767s -> -32767s as (-32767s) [once]
            number.to-zero: 5uy -> 0uy [once]
            constant.increment: 5uy -> 6uy [once]
            number.to-zero: 255uy -> 0uy [once]
            number.to-zero: 5us -> 0us [once]
            constant.increment: 5us -> 6us [once]
            number.to-zero: 65535us -> 0us [once]
            number.to-zero: 5u -> 0u [once]
            constant.increment: 5u -> 6u [once]
            number.to-zero: 4294967295u -> 0u [once]
            number.to-zero: 5UL -> 0UL [once]
            constant.increment: 5UL -> 6UL [once]
            number.to-zero: 18446744073709551615UL -> 0UL [once]
            """);

    [Fact]
    public void Fractions_and_numbers_beyond_a_decimal() =>
        FSharpCode.HasMutants(
            """
            module M
            let d = 5.5
            let d0 = 0.0
            let whole = 5.0
            let nd = -5.5
            let f = 5.5f
            let f0 = 0.0f
            let m = 5.5M
            let m0 = 0M
            let mMost = 79228162514264337593543950335M
            let mLeast = -79228162514264337593543950335M
            let huge = 1e300
            let large = 1e15
            let larger = 1.1e15
            let small = 1e-9
            let smaller = 9e-10
            let negativeHuge = -1e300
            let infinite = 1e999
            """,
            """
            number.to-zero: 5.5 -> 0.0 [once]
            constant.increment: 5.5 -> 6.5 [once]
            constant.negate: 5.5 -> -5.5 as (-5.5) [once]
            number.zero-to-one: 0.0 -> 1.0 [once]
            number.to-zero: 5.0 -> 0.0 [once]
            constant.increment: 5.0 -> 6.0 [once]
            constant.negate: 5.0 -> -5.0 as (-5.0) [once]
            number.to-zero: -5.5 -> 0.0 [once]
            constant.increment: -5.5 -> -4.5 as (-4.5) [once]
            unary.remove-negate: -5.5 -> 5.5 [once]
            number.to-zero: 5.5f -> 0.0f [once]
            constant.increment: 5.5f -> 6.5f [once]
            constant.negate: 5.5f -> -5.5f as (-5.5f) [once]
            number.zero-to-one: 0.0f -> 1.0f [once]
            number.to-zero: 5.5M -> 0M [once]
            constant.increment: 5.5M -> 6.5M [once]
            constant.negate: 5.5M -> -5.5M as (-5.5M) [once]
            number.zero-to-one: 0M -> 1M [once]
            number.to-zero: 79228162514264337593543950335M -> 0M [once]
            constant.negate: 79228162514264337593543950335M -> -79228162514264337593543950335M as (-79228162514264337593543950335M) [once]
            number.to-zero: -79228162514264337593543950335M -> 0M [once]
            constant.increment: -79228162514264337593543950335M -> -79228162514264337593543950334M as (-79228162514264337593543950334M) [once]
            number.to-zero: 1e300 -> 0.0 [once]
            constant.negate: 1e300 -> -1e300 as (-1e300) [once]
            number.to-zero: 1e15 -> 0.0 [once]
            constant.increment: 1e15 -> 1000000000000001.0 [once]
            constant.negate: 1e15 -> -1e15 as (-1e15) [once]
            number.to-zero: 1.1e15 -> 0.0 [once]
            constant.negate: 1.1e15 -> -1.1e15 as (-1.1e15) [once]
            number.to-zero: 1e-9 -> 0.0 [once]
            constant.increment: 1e-9 -> 1.0000000010000000000000000623 [once]
            constant.negate: 1e-9 -> -1e-9 as (-1e-9) [once]
            number.to-zero: 9e-10 -> 0.0 [once]
            constant.negate: 9e-10 -> -9e-10 as (-9e-10) [once]
            number.to-zero: -1e300 -> 0.0 [once]
            unary.remove-negate: -1e300 -> 1e300 [once]
            number.to-zero: 1e999 -> 0.0 [once]
            constant.negate: 1e999 -> -1e999 as (-1e999) [once]
            """);

    [Fact]
    public void A_record_copy_loses_its_changes() =>
        FSharpCode.HasMutants(
            """
            module M
            type R = { A: int; B: int }
            let a r = { r with A = 1 }
            let b = { A = 1; B = 2 }
            let c (f: int -> R) = { f 1 with A = 1 }
            """,
            """
            with.remove: { r with A = 1 } -> r as (r)
            with.remove: { f 1 with A = 1 } -> f 1 as (f 1)
            """,
            "with.*");

    [Fact]
    public void Checked_arithmetic_becomes_unchecked() =>
        FSharpCode.HasMutants(
            """
            module M
            let a (x: int64) = Checked.int x
            let b (x: int) = Checked.(+) x 1
            let c (x: int64) = Microsoft.FSharp.Core.Operators.Checked.int x
            let d xs = List.map Checked.int xs
            """,
            """
            checked.remove: Checked.int -> int
            checked.remove: Checked.(+) -> (+)
            checked.remove: Microsoft.FSharp.Core.Operators.Checked.int -> int
            checked.remove: Checked.int -> int
            """,
            "checked.*");

    [Fact]
    public void Dates_of_one_type_subtract_and_other_types_do_not() =>
        FSharpCode.HasMutants(
            """
            module M
            open System
            let a (day: DateTime) (other: DateTime) = day - other
            let b (day: DateTime) (span: TimeSpan) = day - span
            let c (span: TimeSpan) (rest: TimeSpan) = span - rest
            let d (day: DateTimeOffset) (span: TimeSpan) = day - span
            let e (day: DateTimeOffset) (other: DateTimeOffset) = day - other
            let f (day: DateTime) (span: TimeSpan) = day + span
            """,
            """
            arith.minus-to-plus: day - span -> day + span as (day) + (span)
            arith.minus-to-plus: span - rest -> span + rest as (span) + (rest)
            arith.minus-to-plus: day - span -> day + span as (day) + (span)
            arith.plus-to-minus: day + span -> day - span as (day) - (span)
            """,
            "arith.*");

    [Fact]
    public void Every_type_with_an_order_gets_the_orders() =>
        FSharpCode.HasMutants(
            """
            module M
            open System
            let a1 (a: DateTime) b = a = b
            let a2 (a: DateTimeOffset) b = a = b
            let a3 (a: DateOnly) b = a = b
            let a4 (a: TimeOnly) b = a = b
            let a5 (a: TimeSpan) b = a = b
            let a6 (a: char) b = a = b
            let a7 (a: DayOfWeek) b = a = b
            let b1 (a: int64) b = a = b
            let b2 (a: int16) b = a = b
            let b3 (a: sbyte) b = a = b
            let b4 (a: byte) b = a = b
            let b5 (a: uint16) b = a = b
            let b6 (a: uint32) b = a = b
            let b7 (a: uint64) b = a = b
            let b8 (a: float32) b = a = b
            let b9 (a: float) b = a = b
            let c1 (a: decimal) b = a = b
            let c2 (a: nativeint) b = a = b
            let c3 (a: unativeint) b = a = b
            let d1 (a: string) b = a = b
            let d2 (a: Guid) b = a = b
            let d3 (a: bool) b = a = b
            """,
            """
            eq.eq-to-lt: a = b -> a < b as (a) < (b)
            eq.eq-to-ge: a = b -> a >= b as (a) >= (b)
            eq.eq-to-lt: a = b -> a < b as (a) < (b)
            eq.eq-to-ge: a = b -> a >= b as (a) >= (b)
            eq.eq-to-lt: a = b -> a < b as (a) < (b)
            eq.eq-to-ge: a = b -> a >= b as (a) >= (b)
            eq.eq-to-lt: a = b -> a < b as (a) < (b)
            eq.eq-to-ge: a = b -> a >= b as (a) >= (b)
            eq.eq-to-lt: a = b -> a < b as (a) < (b)
            eq.eq-to-ge: a = b -> a >= b as (a) >= (b)
            eq.eq-to-lt: a = b -> a < b as (a) < (b)
            eq.eq-to-ge: a = b -> a >= b as (a) >= (b)
            eq.eq-to-lt: a = b -> a < b as (a) < (b)
            eq.eq-to-ge: a = b -> a >= b as (a) >= (b)
            eq.eq-to-lt: a = b -> a < b as (a) < (b)
            eq.eq-to-ge: a = b -> a >= b as (a) >= (b)
            eq.eq-to-lt: a = b -> a < b as (a) < (b)
            eq.eq-to-ge: a = b -> a >= b as (a) >= (b)
            eq.eq-to-lt: a = b -> a < b as (a) < (b)
            eq.eq-to-ge: a = b -> a >= b as (a) >= (b)
            eq.eq-to-lt: a = b -> a < b as (a) < (b)
            eq.eq-to-ge: a = b -> a >= b as (a) >= (b)
            eq.eq-to-lt: a = b -> a < b as (a) < (b)
            eq.eq-to-ge: a = b -> a >= b as (a) >= (b)
            eq.eq-to-lt: a = b -> a < b as (a) < (b)
            eq.eq-to-ge: a = b -> a >= b as (a) >= (b)
            eq.eq-to-lt: a = b -> a < b as (a) < (b)
            eq.eq-to-ge: a = b -> a >= b as (a) >= (b)
            eq.eq-to-lt: a = b -> a < b as (a) < (b)
            eq.eq-to-ge: a = b -> a >= b as (a) >= (b)
            eq.eq-to-lt: a = b -> a < b as (a) < (b)
            eq.eq-to-ge: a = b -> a >= b as (a) >= (b)
            eq.eq-to-lt: a = b -> a < b as (a) < (b)
            eq.eq-to-ge: a = b -> a >= b as (a) >= (b)
            eq.eq-to-lt: a = b -> a < b as (a) < (b)
            eq.eq-to-ge: a = b -> a >= b as (a) >= (b)
            eq.eq-to-lt: a = b -> a < b as (a) < (b)
            eq.eq-to-ge: a = b -> a >= b as (a) >= (b)
            """,
            "eq.eq-to-lt", "eq.eq-to-ge");

    [Fact]
    public void Orders_that_do_not_fit_leave_the_others() =>
        FSharpCode.HasMutants(
            """
            module M
            let a (x: string) y = x = y
            let b (x: string) y = x <> y
            let c (x: string) y = x < y
            """,
            """
            eq.eq-to-ne: x = y -> x <> y as (x) <> (y)
            eq.ne-to-eq: x <> y -> x = y as (x) = (y)
            """,
            "eq.*");

    [Fact]
    public void A_string_from_sprintf_is_not_subtracted() =>
        FSharpCode.HasMutantsWithoutTypes(
            """
            module M
            let a b c = sprintf "%d" b + c
            let b b c = c + sprintf "%d%d" b b
            let c b c = other "%d" b + c
            """,
            """
            arith.plus-to-minus: other "%d" b + c -> other "%d" b - c as (other "%d" b) - (c)
            """,
            "arith.*");

    [Fact]
    public void A_string_next_to_a_hole_is_changed() =>
        FSharpCode.HasMutants(
            """
            module M
            let a n = $"{n}", "x"
            let b n = $"{n}{n}", $"x{n}"
            """,
            """
            string.interpolated-to-empty: $"{n}" -> ""
            string.to-empty: "x" -> ""
            string.interpolated-to-empty: $"{n}{n}" -> ""
            string.interpolated-to-empty: $"x{n}" -> ""
            """,
            "string.*");

    [Fact]
    public void An_interpolated_format_stays() =>
        FSharpCode.HasMutants(
            """
            module M
            let a n = printfn $"a{n}"
            let b n = string $"a{n}"
            """,
            """
            string.interpolated-to-empty: $"a{n}" -> ""
            """,
            "string.*");

    [Fact]
    public void Only_the_smallest_number_of_a_type_has_no_opposite() =>
        FSharpCode.HasMutants(
            """
            module M
            let a = -127y, -128y
            let b = -32767s, -32768s
            """,
            """
            unary.remove-negate: -127y -> 127y [once]
            unary.remove-negate: -32767s -> 32767s [once]
            """,
            "unary.*");
}
