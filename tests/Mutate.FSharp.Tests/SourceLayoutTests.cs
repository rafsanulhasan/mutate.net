namespace MutateNet.FSharp.Tests;

/// <summary>What the walk over a file reaches, and which code can be moved.</summary>
public sealed class SourceLayoutTests
{
    [Fact]
    public void Code_that_hangs_back_is_not_moved() =>
        FSharpCode.HasMutants(
            """
            module M
            let hangs (xs: int list) = xs |> List.map (fun x ->
                x + 1)
            let block (f: int -> int) =
                f
                    1

            let blank (x: int) =
                printfn "a"

                x
            """,
            """
            arith.plus-to-minus: x + 1 -> x - 1 as (x) - (1)
            return.default: f\n        1 -> Unchecked.defaultof<_>
            block.remove: printfn "a"\n\n    x -> Unchecked.defaultof<_>
            return.default: x -> Unchecked.defaultof<_>
            """,
            "return.*", "linq.*", "block.*", "arith.*");

    [Fact]
    public void Code_around_a_string_over_several_lines_is_not_moved() =>
        FSharpCode.HasMutants(
            """
            module M
            let text = "a
              b"
            let f (x: int) =
                printfn "a
              b"
                printfn "c"
            let g (x: int) =
                printfn "c"
                $"a
              {x}"
            let h (x: string) =
                match x with
                | "a" -> "b
              c"
                | _ -> "d"
            let two (x: string) =
                printfn "a"; "b
            c"
            let before = [ "a
            b"; string (2
                            + 3) ]
            let sameLines (x: int) = printfn "%d" (x
                                                   + 1), "a
              b"
            """,
            """
            statement.remove-void-call: printfn "c" -> ()
            statement.remove-void-call: printfn "c" -> ()
            switch.remove-arm: "a" -> "b\n  c" ->  [guard]
            string.to-empty: "d" -> ""
            statement.remove-void-call: printfn "a" -> ()
            arith.plus-to-minus: 2\n                + 3 -> 2\n                - 3 [once]
            """,
            "!number.*", "!constant.*");

    [Fact]
    public void Members_types_and_modules_are_walked() =>
        FSharpCode.HasMutants(
            """
            module M
            open System
            type C(size: int) =
                let mutable total = size + 1
                static let shared = Math.Max(1, 2)
                static let twice x = x * 2
                let half x = x / 2
                do printfn "made"
                member val Auto = "a" with get, set
                static member val Fixed = "b"
                member _.Item with get (i: int) = total + i and set (i: int) (v: int) = total <- v - i
                member _.Total = total + 0
                static member Shared = shared * 3
                static member Twice x = twice x
                member _.Half = half total
                override _.ToString() = "c"
                new() = C(3 - 1)
                interface IDisposable with
                    member _.Dispose() = total <- 0
            type R = { A: int } with
                member r.Next = r.A + 1
            type U = X | Y of int with
                static member Of n = if n > 0 then Y n else X
            exception Broken of string with
                override _.Message = "d"
            module Inner =
                let a = "e"
                module Deeper =
                    let b x = x - 1
            type E = One = 1
            [<Obsolete("no")>]
            let marked = "f"
            [<Literal>]
            let L = 3
            [<Literal>]
            let private M2 = "g"
            [<LiteralAttribute>]
            let L3 = "h"
            let inline fast x = x + x
            let o = { new IDisposable with member _.Dispose() = printfn "gone" }
            """,
            """
            arith.plus-to-minus: size + 1 -> size - 1 as (size) - (1)
            math.max-to-min: Math.Max(1, 2) -> Math.Min(1, 2) [once]
            arith.mul-to-div: x * 2 -> x / 2 as (x) / (2)
            arith.div-to-mul: x / 2 -> x * 2 as (x) * (2)
            string.to-empty: "a" -> ""
            string.to-empty: "b" -> "" [once]
            arith.plus-to-minus: total + i -> total - i as (total) - (i)
            statement.remove-expression: total <- v - i -> ()
            arith.minus-to-plus: v - i -> v + i as (v) + (i)
            arith.plus-to-minus: total + 0 -> total - 0 as (total) - (0)
            arith.mul-to-div: shared * 3 -> shared / 3 as (shared) / (3)
            string.to-empty: "c" -> ""
            arith.minus-to-plus: 3 - 1 -> 3 + 1 as (3) + (1)
            statement.remove-expression: total <- 0 -> ()
            arith.plus-to-minus: r.A + 1 -> r.A - 1 as (r.A) - (1)
            conditional.to-true: n > 0 -> true
            conditional.to-false: n > 0 -> false
            conditional.negate: n > 0 -> not (n > 0)
            rel.gt-to-ge: n > 0 -> n >= 0 as (n) >= (0)
            rel.gt-to-le: n > 0 -> n <= 0 as (n) <= (0)
            rel.gt-to-lt: n > 0 -> n < 0 as (n) < (0)
            rel.gt-to-eq: n > 0 -> n = 0 as (n) = (0)
            rel.gt-to-ne: n > 0 -> n <> 0 as (n) <> (0)
            string.to-empty: "d" -> ""
            string.to-empty: "e" -> "" [once]
            arith.minus-to-plus: x - 1 -> x + 1 as (x) + (1)
            string.to-empty: "f" -> "" [once]
            """,
            "!number.*", "!constant.*", "!return.*");

    [Fact]
    public void Every_kind_of_expression_is_walked() =>
        FSharpCode.HasMutants(
            """
            module M
            open System.Threading.Tasks
            let a (xs: int[]) = xs[1 + 2]
            let b (xs: string[]) = xs |> Array.map _.Trim('a')
            let b2 (xs: string[]) = xs |> Array.map _.Replace("b", "c").Substring(1 + 1).Length
            let b3 (xs: string[]) = xs |> Array.map _.Length
            let c = lazy ("d" + "e")
            let d () = try "f" with | Failure m when m = "g" -> "h" | _ -> "i"
            let e (x: obj) = x :?> string, box "j"
            let f (x: int) = typeof<string>, id<string> "k"
            let g = "l", struct ("m", true)
            let h () = assert (1 + 1 = 2)
            let i (t: Task<string>) = task {
                let! x = t
                and! y = Task.FromResult "n"
                use! z = Task.FromResult(new System.IO.StringReader "o")
                return x + y }
            let j x = match x with "p" -> "q" | y when y = "r" -> "s" | _ -> "t"
            let k = fun (x: int) (y: int) -> x + y
            let l = function true -> "u" | false -> "v"
            let m (r: int byref) = &r
            let n () = let mutable x = 1 + 1 in System.Threading.Interlocked.Increment(&x)
            let o xs = [ for x in xs do if x > 1 then yield "w" else yield! [ "x" ] ]
            let p () = (("y"))
            let q () = begin "z" end
            let r = -1 + 2
            let rec s x = if x = 0 then "A" else t x
            and t x = "B" + s (x - 1)
            let u = id >> (fun x -> x + 1)
            let v (x: int) = (x + 1).ToString("C")
            let w = ("D" : string)
            let z () = printf "%s" "E"; printfn "%s" ("F" + "G")
            """,
            """
            arith.plus-to-minus: 1 + 2 -> 1 - 2 as (1) - (2)
            string.to-empty: "b" -> ""
            string.to-empty: "c" -> ""
            arith.plus-to-minus: 1 + 1 -> 1 - 1 as (1) - (1)
            string.to-empty: "d" -> "" [once]
            string.to-empty: "e" -> "" [once]
            string.to-empty: "f" -> ""
            string.to-empty: "g" -> ""
            string.to-empty: "h" -> ""
            string.to-empty: "i" -> ""
            string.to-empty: "j" -> ""
            string.to-empty: "k" -> ""
            string.to-empty: "l" -> "" [once]
            string.to-empty: "m" -> "" [once]
            bool.true-to-false: true -> false [once]
            arith.plus-to-minus: 1 + 1 -> 1 - 1 as (1) - (1)
            string.to-empty: "n" -> ""
            string.to-empty: "o" -> ""
            string.to-empty: "q" -> ""
            string.to-empty: "r" -> ""
            string.to-empty: "s" -> ""
            string.to-empty: "t" -> ""
            arith.plus-to-minus: x + y -> x - y as (x) - (y)
            string.to-empty: "u" -> ""
            string.to-empty: "v" -> ""
            arith.plus-to-minus: 1 + 1 -> 1 - 1 as (1) - (1)
            string.to-empty: "w" -> ""
            string.to-empty: "x" -> ""
            string.to-empty: "y" -> ""
            string.to-empty: "z" -> ""
            arith.plus-to-minus: -1 + 2 -> -1 - 2 as (-1) - (2) [once]
            string.to-empty: "A" -> ""
            string.to-empty: "B" -> ""
            arith.minus-to-plus: x - 1 -> x + 1 as (x) + (1)
            arith.plus-to-minus: x + 1 -> x - 1 as (x) - (1)
            arith.plus-to-minus: x + 1 -> x - 1 as (x) - (1)
            string.to-empty: "C" -> ""
            string.to-empty: "D" -> "" [once]
            string.to-empty: "E" -> ""
            string.to-empty: "F" -> ""
            string.to-empty: "G" -> ""
            """,
            "string.*", "bool.*", "arith.*");

    [Fact]
    public void Code_that_runs_when_the_module_starts_runs_once() =>
        FSharpCode.HasMutants(
            """
            module M
            let a = 1 + 2
            let b () = 1 + 2
            let c = let x = 1 + 2 in x
            let d = let f y = 1 + y in f 1
            let e = fun x -> 1 + 2
            let f = function 1 -> 1 + 2 | _ -> 3
            let g = if true then 1 + 2 else 3
            let h = match 1 with 1 -> 1 + 2 | _ -> 3
            let i = try 1 + 2 with _ -> 3
            let j = lazy (1 + 2)
            let k = seq { 1 + 2 }
            let l = [ 1 + 2 ]
            let m = abs (1 + 2)
            let n = $"{1 + 2}"
            let o = [| for x in 1 .. 2 -> x + 2 |]
            module N =
                let p = 1 + 2
                let q x = 1 + 2
            do printfn "%d" (1 + 2)
            printfn "%b" true
            """,
            """
            arith.plus-to-minus: 1 + 2 -> 1 - 2 as (1) - (2) [once]
            arith.plus-to-minus: 1 + 2 -> 1 - 2 as (1) - (2)
            arith.plus-to-minus: 1 + 2 -> 1 - 2 as (1) - (2) [once]
            arith.plus-to-minus: 1 + y -> 1 - y as (1) - (y)
            arith.plus-to-minus: 1 + 2 -> 1 - 2 as (1) - (2)
            arith.plus-to-minus: 1 + 2 -> 1 - 2 as (1) - (2)
            bool.true-to-false: true -> false [once]
            arith.plus-to-minus: 1 + 2 -> 1 - 2 as (1) - (2) [once]
            arith.plus-to-minus: 1 + 2 -> 1 - 2 as (1) - (2) [once]
            arith.plus-to-minus: 1 + 2 -> 1 - 2 as (1) - (2) [once]
            arith.plus-to-minus: 1 + 2 -> 1 - 2 as (1) - (2) [once]
            arith.plus-to-minus: 1 + 2 -> 1 - 2 as (1) - (2) [once]
            arith.plus-to-minus: 1 + 2 -> 1 - 2 as (1) - (2) [once]
            arith.plus-to-minus: 1 + 2 -> 1 - 2 as (1) - (2) [once]
            arith.plus-to-minus: 1 + 2 -> 1 - 2 as (1) - (2) [once]
            arith.plus-to-minus: x + 2 -> x - 2 as (x) - (2) [once]
            arith.plus-to-minus: 1 + 2 -> 1 - 2 as (1) - (2) [once]
            arith.plus-to-minus: 1 + 2 -> 1 - 2 as (1) - (2)
            arith.plus-to-minus: 1 + 2 -> 1 - 2 as (1) - (2) [once]
            bool.true-to-false: true -> false [once]
            """,
            "arith.*", "bool.*");

    [Fact]
    public void Strings_over_several_lines_stay_where_they_are() =>
        FSharpCode.HasMutants(
            """"
            module M
            let a b n =
                (b && $"""x
            {n + 1}
            deep""" = "") || b
            let c b =
                (b && "x
                  deep" = "") || b
            let d b n =
                (b && $"x{n + 1}" = "") || b
            """",
            """
            arith.plus-to-minus: n + 1 -> n - 1 as (n) - (1)
            logic.or-to-and: (b && $"x{n + 1}" = "") || b -> (b && $"x{n + 1}" = "") && b as ((b && $"x{n + 1}" = "")) && (b)
            logic.and-to-or: b && $"x{n + 1}" = "" -> b || $"x{n + 1}" = "" as (b) || ($"x{n + 1}" = "")
            arith.plus-to-minus: n + 1 -> n - 1 as (n) - (1)
            """,
            "logic.*", "arith.*");

    [Fact]
    public void Base_calls_attributes_and_functions_by_cases() =>
        FSharpCode.HasMutants(
            """
            module M
            open System
            type E() =
                inherit Exception("x")
            [<Literal; Obsolete>]
            let L = "l"
            let f g = function 1 -> g 1 | _ -> g 2
            let g (x: int) = match x + 1 with 1 -> 1 | _ -> 2
            """,
            """
            string.to-empty: "x" -> ""
            switch.remove-arm: 1 -> g 1 ->  [guard]
            number.to-zero: 1 -> 0
            constant.increment: 1 -> 2
            constant.negate: 1 -> -1 as (-1)
            number.to-zero: 2 -> 0
            constant.increment: 2 -> 3
            constant.negate: 2 -> -2 as (-2)
            arith.plus-to-minus: x + 1 -> x - 1 as (x) - (1)
            number.to-zero: 1 -> 0
            constant.increment: 1 -> 2
            constant.negate: 1 -> -1 as (-1)
            switch.remove-arm: 1 -> 1 ->  [guard]
            number.to-zero: 1 -> 0
            constant.increment: 1 -> 2
            constant.negate: 1 -> -1 as (-1)
            number.to-zero: 2 -> 0
            constant.increment: 2 -> 3
            constant.negate: 2 -> -2 as (-2)
            """);

    [Fact]
    public void Loops_and_matches_have_code_in_their_heads() =>
        FSharpCode.HasMutants(
            """
            module M
            let a (g: int -> unit) x =
                while x + 1 > 2 do g 3
                for i = x + 4 to x + 5 do g i
                for i in [ x + 6 ] do g i
            let b (g: int -> System.Threading.Tasks.Task<int>) = task {
                match! g (1 + 2) with
                | 1 -> do! System.Threading.Tasks.Task.Delay 1
                | _ -> do! System.Threading.Tasks.Task.Delay 2
                return 3 }
            """,
            """
            arith.plus-to-minus: x + 1 -> x - 1 as (x) - (1)
            number.to-zero: 1 -> 0
            number.to-zero: 2 -> 0
            statement.remove-void-call: g 3 -> ()
            number.to-zero: 3 -> 0
            arith.plus-to-minus: x + 4 -> x - 4 as (x) - (4)
            number.to-zero: 4 -> 0
            arith.plus-to-minus: x + 5 -> x - 5 as (x) - (5)
            number.to-zero: 5 -> 0
            statement.remove-void-call: g i -> ()
            arith.plus-to-minus: x + 6 -> x - 6 as (x) - (6)
            number.to-zero: 6 -> 0
            statement.remove-void-call: g i -> ()
            arith.plus-to-minus: 1 + 2 -> 1 - 2 as (1) - (2)
            number.to-zero: 1 -> 0
            number.to-zero: 2 -> 0
            statement.remove-expression: do! System.Threading.Tasks.Task.Delay 1 -> () [statement]
            number.to-zero: 1 -> 0
            statement.remove-expression: do! System.Threading.Tasks.Task.Delay 2 -> () [statement]
            number.to-zero: 2 -> 0
            number.to-zero: 3 -> 0
            """,
            "arith.*", "statement.*", "number.*");

    [Fact]
    public void One_statement_of_a_computation_is_kept() =>
        FSharpCode.HasMutants(
            """
            module M
            let a = [ 1; 2 ]
            let b = [| 1; 2 |]
            let c (g: int -> unit) = task { g 1 }
            let d (g: int -> unit) = seq {
                yield 1
                g 2 }
            """,
            """
            collection.list-to-empty: [ 1; 2 ] -> [] [once]
            number.to-zero: 1 -> 0 [once]
            number.to-zero: 2 -> 0 [once]
            collection.array-to-empty: [| 1; 2 |] -> [||] [once]
            number.to-zero: 1 -> 0 [once]
            number.to-zero: 2 -> 0 [once]
            statement.remove-void-call: g 1 -> () [statement]
            number.to-zero: 1 -> 0
            block.remove: yield 1\n    g 2 -> () [statement]
            statement.remove-yield-return: yield 1 -> () [statement]
            number.to-zero: 1 -> 0
            number.to-zero: 2 -> 0
            """,
            "statement.*", "block.*", "number.*", "collection.*");

    [Fact]
    public void Properties_and_records_hold_code() =>
        FSharpCode.HasMutants(
            """
            module M
            type S() =
                member val Title = "" with get, set
                member val Next: int -> int = id with get, set
            type R = { A: int; B: int }
            let a = new S(Title = "x")
            let b = {| A = 1 + 2 |}
            let c f = { f (1 + 2) with A = 3 }
            let d (t: S) = t.Next (1 + 2)
            """,
            """
            arith.plus-to-minus: 1 + 2 -> 1 - 2 as (1) - (2) [once]
            arith.plus-to-minus: 1 + 2 -> 1 - 2 as (1) - (2)
            arith.plus-to-minus: 1 + 2 -> 1 - 2 as (1) - (2)
            """,
            "eq.*", "arith.*");

    [Fact]
    public void A_hole_over_several_lines_is_not_moved() =>
        FSharpCode.HasMutants(
            """"
            module M
            let a n = 
                let x = 1
                $"""x{n
                           + 1}y"""
            """",
            "",
            "arith.*", "logic.*");

    [Fact]
    public void A_script_like_file_is_mutated_from_its_first_character() =>
        FSharpCode.HasMutantsWithoutTypes(
            """
            printfn "a"
            """,
            """
            statement.remove-void-call: printfn "a" -> () [once]
            """);

    [Fact]
    public void Arguments_in_a_dot_lambda_are_code() =>
        FSharpCode.HasMutants(
            """
            module M
            let a (xs: string list) = xs |> List.map _.Substring(1 + 2).Trim().Substring(3 + 4)
            """,
            """
            arith.plus-to-minus: 1 + 2 -> 1 - 2 as (1) - (2)
            arith.plus-to-minus: 3 + 4 -> 3 - 4 as (3) - (4)
            """,
            "arith.*");

    [Fact]
    public void A_string_on_one_line_moves_with_the_code_around_it() =>
        FSharpCode.HasMutants(
            """
            module M
            let a b n =
                (b
                 && $"x{n}" = "") || b
            let c b =
                (b
                 && "x" = "") || b
            """,
            """
            logic.or-to-and: (b\n     && $"x{n}" = "") || b -> (b\n     && $"x{n}" = "") && b
            logic.and-to-or: b\n     && $"x{n}" = "" -> b\n     || $"x{n}" = ""
            string.interpolated-to-empty: $"x{n}" -> ""
            string.empty-to-filled: "" -> "mutate.net"
            logic.or-to-and: (b\n     && "x" = "") || b -> (b\n     && "x" = "") && b
            logic.and-to-or: b\n     && "x" = "" -> b\n     || "x" = ""
            string.to-empty: "x" -> ""
            string.empty-to-filled: "" -> "mutate.net"
            """,
            "logic.*", "string.*");
}
