namespace MutateNet.FSharp.Tests;

/// <summary>Function bodies, statements, match arms and returned values: every mutant of small sources.</summary>
public sealed class StatementMutantTests
{
    [Fact]
    public void A_function_body_of_several_statements_is_emptied() =>
        FSharpCode.HasMutants(
            """
            module M
            let single (x: int) = x + 1
            let unit' (x: int) =
                printfn "a"
                printfn "b"
            let value (x: int) =
                printfn "a"
                x
            let local (x: int) =
                let y = x
                y
            let typed (x: int) : int =
                printfn "a"
                x
            let noParameters =
                printfn "a"
                1
            let unitParameter () =
                printfn "a"
                1
            type C(x: int) =
                member _.F(y: int) =
                    printfn "a"
                    x + y
                member _.P =
                    printfn "a"
                    x
                static member G() =
                    printfn "a"
                    printfn "b"
            let outer xs =
                let inner (x: int) =
                    printfn "a"
                    x
                List.map inner xs
            """,
            """
            block.remove: printfn "a"\n    printfn "b" -> ()
            block.remove: printfn "a"\n    x -> Unchecked.defaultof<_>
            block.remove: let y = x\n    y -> Unchecked.defaultof<_>
            block.remove: printfn "a"\n    x -> Unchecked.defaultof<_>
            block.remove: printfn "a"\n    1 -> Unchecked.defaultof<_>
            block.remove: printfn "a"\n        x + y -> Unchecked.defaultof<_>
            block.remove: printfn "a"\n        x -> Unchecked.defaultof<_>
            block.remove: printfn "a"\n        printfn "b" -> ()
            block.remove: let inner (x: int) =\n        printfn "a"\n        x\n    List.map inner xs -> Unchecked.defaultof<_>
            block.remove: printfn "a"\n        x -> Unchecked.defaultof<_>
            """,
            "block.remove");

    [Fact]
    public void A_computation_expression_of_several_statements_is_emptied() =>
        FSharpCode.HasMutants(
            """
            module M
            let taskOne () = task { return 1 }
            let taskMany () = task {
                let x = 1
                return x }
            let taskSequence () = task {
                printfn "a"
                return 1 }
            let background () = backgroundTask {
                printfn "a"
                return 1 }
            let asyncMany () = async {
                printfn "a"
                return 1 }
            let sequence () = seq {
                yield 1
                yield 2 }
            let implicit () = seq {
                1
                2 }
            let oneYield () = seq { yield 1 }
            let sameLine () = task { let x = 1 in return x }, 1
            let filtered xs = query {
                for x in xs do
                    where (x > 1)
                    select x }
            """,
            """
            block.remove: let x = 1\n    return x -> return Unchecked.defaultof<_> [statement]
            block.remove: printfn "a"\n    return 1 -> return Unchecked.defaultof<_> [statement]
            block.remove: printfn "a"\n    return 1 -> return Unchecked.defaultof<_> [statement]
            block.remove: printfn "a"\n    return 1 -> return Unchecked.defaultof<_> [statement]
            block.remove: yield 1\n    yield 2 -> () [statement]
            """,
            "block.remove");

    [Fact]
    public void Branches_and_loops_of_several_statements_are_emptied() =>
        FSharpCode.HasMutants(
            """
            module M
            let ifs a =
                if a then
                    printfn "a"
                    printfn "b"
                1
            let elses a =
                if a then printfn "a"
                else
                    printfn "a"
                    printfn "b"
                1
            let elifs a b =
                if a then
                    printfn "a"
                    printfn "b"
                elif b then
                    printfn "c"
                    printfn "d"
                1
            let values a =
                if a then
                    printfn "a"
                    1
                else
                    printfn "b"
                    2
            let whiles a =
                while a do
                    printfn "a"
                    printfn "b"
            let fors a =
                for i = 1 to a do
                    printfn "a"
                    printfn "b"
            let foreaches a =
                for i in 1 .. a do
                    printfn "a"
                    printfn "b"
            let finals a =
                try
                    1
                finally
                    printfn "a"
                    printfn "b"
            let single a =
                if a then printfn "a"
                while a do printfn "b"
                1
            """,
            """
            block.remove: if a then\n        printfn "a"\n        printfn "b"\n    1 -> Unchecked.defaultof<_>
            block.remove: printfn "a"\n        printfn "b" -> ()
            block.remove: if a then printfn "a"\n    else\n        printfn "a"\n        printfn "b"\n    1 -> Unchecked.defaultof<_>
            block.remove: printfn "a"\n        printfn "b" -> ()
            block.remove: if a then\n        printfn "a"\n        printfn "b"\n    elif b then\n        printfn "c"\n        printfn "d"\n    1 -> Unchecked.defaultof<_>
            block.remove: printfn "a"\n        printfn "b" -> ()
            block.remove: printfn "c"\n        printfn "d" -> ()
            block.remove: printfn "a"\n        printfn "b" -> ()
            block.remove: printfn "a"\n        printfn "b" -> ()
            block.remove: printfn "a"\n        printfn "b" -> ()
            block.remove: printfn "a"\n        printfn "b" -> ()
            block.remove: if a then printfn "a"\n    while a do printfn "b"\n    1 -> Unchecked.defaultof<_>
            """,
            "block.remove");

    [Fact]
    public void Blocks_of_a_computation_expression_are_emptied_where_its_builder_allows() =>
        FSharpCode.HasMutants(
            """
            module M
            let inTask a = task {
                if a then
                    printfn "a"
                    do! System.Threading.Tasks.Task.Delay 1
                return 1 }
            let yields a = [
                if a then
                    yield 1
                    yield 2 ]
            let implicit a = [
                if a then
                    1
                    2 ]
            let arrays a = [|
                if a then
                    yield 1
                    yield 2 |]
            let custom (other: AsyncBuilder) a = other {
                if a then
                    printfn "a"
                    printfn "b"
                return 1 }
            """,
            """
            block.remove: if a then\n        printfn "a"\n        do! System.Threading.Tasks.Task.Delay 1\n    return 1 -> return Unchecked.defaultof<_> [statement]
            block.remove: printfn "a"\n        do! System.Threading.Tasks.Task.Delay 1 -> () [statement]
            block.remove: yield 1\n        yield 2 -> () [statement]
            """,
            "block.remove");

    [Fact]
    public void Every_kind_of_statement_is_removed() =>
        FSharpCode.HasMutantsWithoutTypes(
            """
            module M
            let calls (c: C) =
                f 1
                c.Run()
                c.Run
                x |> f
                f <| x
                x + f 1
                ignore (f 1)
                f 1 |> ignore
                List.iter f [ 1 ]
                f 1
            let sets (c: C) =
                x <- 1
                c.Name <- 2
                c.Names[0] <- 3
                c.[0] <- 4
                c.Items(0) <- 5
                (c).Items(0) <- 5
                (f c).Name <- 6
                ()
            let throws a =
                raise (E "a")
                failwith "a"
                failwithf "a %d" 1
                invalidArg "a" "b"
                invalidOp "a"
                nullArg "a"
                Other.raise 1
                reraise ()
                ()
            do f 1
            f 2
            """,
            """
            statement.remove-void-call: f 1 -> ()
            statement.remove-void-call: c.Run() -> ()
            statement.remove-void-call: x |> f -> ()
            statement.remove-expression: ignore (f 1) -> ()
            statement.remove-expression: f 1 |> ignore -> ()
            statement.remove-void-call: List.iter f [ 1 ] -> ()
            statement.remove-expression: x <- 1 -> ()
            statement.remove-expression: c.Name <- 2 -> ()
            statement.remove-expression: c.Names[0] <- 3 -> ()
            statement.remove-expression: c.[0] <- 4 -> ()
            statement.remove-expression: c.Items(0) <- 5 -> ()
            statement.remove-expression: (c).Items(0) <- 5 -> ()
            statement.remove-expression: (f c).Name <- 6 -> ()
            statement.remove-throw: raise (E "a") -> ()
            statement.remove-throw: failwith "a" -> ()
            statement.remove-throw: failwithf "a %d" 1 -> ()
            statement.remove-throw: invalidArg "a" "b" -> ()
            statement.remove-throw: invalidOp "a" -> ()
            statement.remove-throw: nullArg "a" -> ()
            statement.remove-void-call: Other.raise 1 -> ()
            statement.remove-throw: reraise () -> ()
            statement.remove-void-call: f 1 -> () [once]
            statement.remove-void-call: f 2 -> () [once]
            """,
            "statement.*");

    [Fact]
    public void Statements_are_removed_wherever_a_block_stands() =>
        FSharpCode.HasMutantsWithoutTypes(
            """
            module M
            let f a =
                if a then f 1
                if a then f 2 else f 3
                let x = if a then g 4 else g 5
                while a do f 6
                for i in g 7 do f 8
                for i = g 9 to g 10 do f 11
                try f 12 finally f 13
                try f 14 with _ -> f 15
                match g 16 with
                | 1 -> f 17
                | _ -> f 18
                let h = fun y -> g 19
                (f 20)
                do f 21
                begin f 22 end
                use z = g 23
                g 24
            """,
            """
            statement.remove-void-call: f 1 -> ()
            statement.remove-void-call: f 2 -> ()
            statement.remove-void-call: f 3 -> ()
            statement.remove-void-call: f 6 -> ()
            statement.remove-void-call: f 8 -> ()
            statement.remove-void-call: f 11 -> ()
            statement.remove-void-call: f 12 -> ()
            statement.remove-void-call: f 13 -> ()
            statement.remove-void-call: f 14 -> ()
            statement.remove-void-call: f 15 -> ()
            statement.remove-void-call: f 17 -> ()
            statement.remove-void-call: f 18 -> ()
            statement.remove-void-call: f 21 -> ()
            """,
            "statement.*");

    [Fact]
    public void Statements_of_computation_expressions_are_removed() =>
        FSharpCode.HasMutants(
            """
            module M
            open System.Threading.Tasks
            let f (g: int -> unit) (t: Task) = task {
                do! t
                g 1
                g 2 |> ignore
                if true then do! t
                return! Task.FromResult 1 }
            let a (g: int -> unit) = async {
                do! Async.Sleep 1
                g 1
                failwith "x"
                return () }
            let s (g: int -> unit) = seq {
                g 1
                yield 1
                yield! [ 2 ]
                if true then yield 3 }
            let l = [
                yield 1
                yield 2 // the second
                yield! [ 3 ] ]
            let one = [ yield 1; yield 2 ]
            let arr = [| yield 1
                         yield 2 |]
            let arrow = [ for x in 1 .. 2 -> x ]
            let custom (other: AsyncBuilder) (g: int -> unit) = other {
                do! Async.Sleep 1
                g 1
                return 1 }
            """,
            """
            statement.remove-expression: do! t -> () [statement]
            statement.remove-void-call: g 1 -> () [statement]
            statement.remove-expression: g 2 |> ignore -> () [statement]
            statement.remove-expression: do! t -> () [statement]
            statement.remove-expression: do! Async.Sleep 1 -> () [statement]
            statement.remove-void-call: g 1 -> () [statement]
            statement.remove-throw: failwith "x" -> () [statement]
            statement.remove-yield-return: yield 1 -> () [statement]
            statement.remove-yield-return: yield! [ 2 ] -> () [statement]
            statement.remove-yield-return: yield 3 -> () [statement]
            statement.remove-yield-return: yield 1 -> () [statement] [once]
            statement.remove-yield-return: yield 2 -> () [statement] [once]
            statement.remove-yield-return: yield! [ 3 ] -> () [statement] [once]
            statement.remove-yield-return: yield 2 -> () [statement] [once]
            statement.remove-yield-return: yield 1 -> () [statement] [once]
            """,
            "statement.*");

    [Fact]
    public void Match_arms_are_switched_off_but_not_the_last_resort() =>
        FSharpCode.HasMutantsWithoutTypes(
            """
            module M
            let f x =
                match x with
                | 0 -> 1
                | n when n > 0 -> 2
                | (3 | 4) -> 3
                | _ when true -> 5
                | _ -> 4
            let only x = match x with Some y -> y
            let two x = match x with Some y -> y | None -> 0
            let asked = function 1 -> 2 | _ -> 0
            let long x =
                match x with
                | n when (n > 1
                          && n < 5) -> 1
                | n when n > 7
                         && n < 9 -> 2
                | _ -> 3
            let once = match 1 with 1 -> 2 | _ -> 0
            let value = other {
                match! t with
                | 1 -> return 1
                | _ -> return 0 }
            """,
            """
            switch.remove-arm: 0 -> 1 ->  [guard]
            switch.remove-arm: n when n > 0 -> 2 ->  as false
            number.zero-to-one: 0 -> 1
            switch.remove-arm: (3 | 4) -> 3 ->  [guard]
            switch.remove-arm: _ when true -> 5 ->  as false
            bool.true-to-false: true -> false
            switch.remove-arm: Some y -> y ->  [guard]
            switch.remove-arm: None -> 0 ->  [guard]
            number.zero-to-one: 0 -> 1
            switch.remove-arm: 1 -> 2 ->  [guard]
            number.zero-to-one: 0 -> 1
            switch.remove-arm: n when (n > 1\n              && n < 5) -> 1 ->  as false
            switch.remove-arm: n when n > 7\n             && n < 9 -> 2 ->  as false
            switch.remove-arm: 1 -> 2 ->  [guard] [once]
            number.zero-to-one: 0 -> 1 [once]
            switch.remove-arm: 1 -> return 1 ->  [guard] [once]
            number.zero-to-one: 0 -> 1 [once]
            """,
            "switch.*", "bool.*", "number.zero-to-one");

    [Fact]
    public void Patterns_that_can_match_together_swap_or_and_and() =>
        FSharpCode.HasMutants(
            """
            module M
            open System
            let types (x: obj) =
                match x with
                | :? string | :? int -> 1
                | _ -> 2
            let cases x =
                match x with
                | Some 1 | None -> 1
                | _ -> 2
            let tuples p = match p with (0, _) | (_, 0) -> 1 | _ -> 2
            let left (p: int * int) = match p with (0, _) | _ -> 1
            let nested (x: obj) = match x with (((:? string) | (:? int)) : obj) -> 1 | _ -> 2
            let three (x: obj) = match x with :? string | :? int | :? float -> 1 | _ -> 2
            let both p = match p with (1, _) & (_, 2) -> 1 | _ -> 2
            let bothSpaced p = match p with (1, _)   &   (_, 2) -> 1 | _ -> 2
            let bothNamed p = match p with (x, _) & (_, 2) -> x | _ -> 2
            let bothNamed2 p = match p with (1, _) & (_, (x)) -> x | _ -> 2
            let bothWhole p = match p with (1, _) & q -> fst q | _ -> 2
            let bothAs p = match p with (1, _) & ((_, 2) as q) -> fst q | _ -> 2
            let bothCase p = match p with (Some x, _) & (_, 1) -> x | _ -> 2
            let bothConst p = match p with (Some 1, _) & (_, 1) -> 1 | _ -> 2
            let all p = match p with (1, _) & (_, 2) & (_, _) -> 1 | _ -> 2
            let test (x: obj) = x :? string
            let asked = function (0, _) | (_, 0) -> 1 | _ -> 2
            let inTask (x: obj) = task {
                match x with
                | :? string | :? int -> return 1
                | _ -> return 2 }
            let caught f = try f () with :? InvalidOperationException | :? ArgumentException -> 1
            """,
            """
            pattern.or-to-and: match x with\n    | :? string | :? int -> 1\n    | _ -> 2 -> match x with\n    | :? string & :? int -> 1\n    | _ -> 2
            pattern.or-to-and: match p with (0, _) | (_, 0) -> 1 | _ -> 2 -> match p with (0, _) & (_, 0) -> 1 | _ -> 2
            pattern.or-to-and: match p with (0, _) | _ -> 1 -> match p with (0, _) & _ -> 1
            pattern.or-to-and: match x with (((:? string) | (:? int)) : obj) -> 1 | _ -> 2 -> match x with (((:? string) & (:? int)) : obj) -> 1 | _ -> 2
            pattern.or-to-and: match x with :? string | :? int | :? float -> 1 | _ -> 2 -> match x with :? string & :? int | :? float -> 1 | _ -> 2
            pattern.or-to-and: match x with :? string | :? int | :? float -> 1 | _ -> 2 -> match x with :? string | :? int & :? float -> 1 | _ -> 2
            pattern.and-to-or: match p with (1, _) & (_, 2) -> 1 | _ -> 2 -> match p with (1, _) | (_, 2) -> 1 | _ -> 2
            pattern.and-to-or: match p with (1, _)   &   (_, 2) -> 1 | _ -> 2 -> match p with (1, _)   |   (_, 2) -> 1 | _ -> 2
            pattern.and-to-or: match p with (Some 1, _) & (_, 1) -> 1 | _ -> 2 -> match p with (Some 1, _) | (_, 1) -> 1 | _ -> 2
            pattern.negate: x :? string -> not (x :? string)
            pattern.or-to-and: function (0, _) | (_, 0) -> 1 | _ -> 2 -> function (0, _) & (_, 0) -> 1 | _ -> 2
            pattern.or-to-and: match x with\n    | :? string | :? int -> return 1\n    | _ -> return 2 -> match x with\n    | :? string & :? int -> return 1\n    | _ -> return 2 [statement]
            """,
            "pattern.*");

    [Fact]
    public void Patterns_with_named_fields_stay() =>
        FSharpCode.HasMutants(
            """
            module M
            type Shape = Box of width: int * height: int | Dot
            type Point = { X: int; Y: int }
            let a s = match s with Box(width = 1) & Box(height = 2) -> 1 | _ -> 2
            let b s = match s with Box(1, _) & Box(_, 2) -> 1 | _ -> 2
            let d s = match s with { X = 1 } | { Y = 2 } -> 1 | _ -> 2
            let c s = match s with { X = 1 } & { Y = 2 } -> 1 | _ -> 2
            """,
            """
            pattern.and-to-or: match s with Box(1, _) & Box(_, 2) -> 1 | _ -> 2 -> match s with Box(1, _) | Box(_, 2) -> 1 | _ -> 2
            pattern.or-to-and: match s with { X = 1 } | { Y = 2 } -> 1 | _ -> 2 -> match s with { X = 1 } & { Y = 2 } -> 1 | _ -> 2
            """,
            "pattern.*");

    [Fact]
    public void Every_returned_type_has_a_plain_value() =>
        FSharpCode.HasMutants(
            """
            module M
            open System
            open System.Collections.Generic
            open System.Threading.Tasks
            type E = A = 0
            type Shape = Circle
            let text (f: unit -> string) = f ()
            let list (f: unit -> int list) = f ()
            let set' (f: unit -> Set<int>) = f ()
            let map (f: unit -> Map<int, int>) = f ()
            let sequence (f: unit -> int seq) = f ()
            let array (f: unit -> int[]) = f ()
            let array2 (f: unit -> int[,]) = f ()
            let readOnlyList (f: unit -> IReadOnlyList<int>) = f ()
            let readOnlyCollection (f: unit -> IReadOnlyCollection<int>) = f ()
            let collection (f: unit -> ICollection<int>) = f ()
            let ilist (f: unit -> IList<int>) = f ()
            let mutableList (f: unit -> List<int>) = f ()
            let hashSet (f: unit -> HashSet<int>) = f ()
            let queue (f: unit -> Queue<int>) = f ()
            let stack (f: unit -> Stack<int>) = f ()
            let dictionary (f: unit -> Dictionary<int, int>) = f ()
            let option' (f: unit -> int option) = f ()
            let valueOption (f: unit -> int voption) = f ()
            let boolean (f: unit -> bool) = f ()
            let number (f: unit -> int) = f ()
            let date (f: unit -> DateTime) = f ()
            let enum' (f: unit -> E) = f ()
            let structs (f: unit -> struct (int * int)) = f ()
            let tuple (f: unit -> int * int) = f ()
            let shape (f: unit -> Shape) = f ()
            let unit' (f: unit -> unit) = f ()
            let func (f: unit -> int -> int) = f ()
            let generic (f: unit -> 'a) = f ()
            let obj' (f: unit -> obj) = f ()
            let reference (xs: int[]) : byref<int> = &xs[0]
            let plainTask (f: unit -> Task<int>) = f ()
            """,
            """
            return.empty-string: f () -> ""
            return.empty-collection: f () -> []
            return.empty-collection: f () -> Set.empty
            return.empty-collection: f () -> Map.empty
            return.empty-collection: f () -> Seq.empty
            return.empty-collection: f () -> [||]
            return.empty-collection: f () -> ([||] :> System.Collections.Generic.IReadOnlyList<_>)
            return.empty-collection: f () -> ([||] :> System.Collections.Generic.IReadOnlyCollection<_>)
            return.empty-collection: f () -> ([||] :> System.Collections.Generic.ICollection<_>)
            return.empty-collection: f () -> ([||] :> System.Collections.Generic.IList<_>)
            return.empty-collection: f () -> System.Collections.Generic.List<_>()
            return.empty-collection: f () -> System.Collections.Generic.HashSet<_>()
            return.empty-collection: f () -> System.Collections.Generic.Queue<_>()
            return.empty-collection: f () -> System.Collections.Generic.Stack<_>()
            return.empty-collection: f () -> System.Collections.Generic.Dictionary<_, _>()
            return.default: f () -> None
            return.default: f () -> ValueNone
            return.default: f () -> false
            return.default: f () -> Unchecked.defaultof<_>
            return.default: f () -> Unchecked.defaultof<_>
            return.default: f () -> Unchecked.defaultof<_>
            return.default: f () -> Unchecked.defaultof<_>
            return.default: f () -> Unchecked.defaultof<_>
            """,
            "return.*");

    [Fact]
    public void Each_value_a_function_can_end_with_is_replaced() =>
        FSharpCode.HasMutants(
            """
            module M
            let paren (f: unit -> int) = (f ())
            let sequential (f: unit -> int) = printfn "a"; f ()
            let local (f: unit -> int) =
                let x = 1
                f ()
            let branches a (f: unit -> int) = if a then f () else f () + 1
            let matches a (f: unit -> int) = match a with 1 -> f () | _ -> f () + 1
            let tries (f: unit -> int) = try f () with _ -> f () + 1
            let finals (f: unit -> int) = try f () finally printfn "a"
            let throws () : int = failwith "a"
            let throwsIf a (f: unit -> int) = if a then raise (System.Exception "a") else f ()
            let nothing () : int option = None
            let nothing2 () : int voption = ValueNone
            let emptySeq () : int seq = Seq.empty
            let emptyText () = System.String.Empty
            let constant () = 5
            let zero () : string = null
            let lambda () = fun x -> x + 1
            let matched () = function 1 -> 2 | x -> x
            let typed (f: unit -> int) : int = f ()
            let interpolated n = $"{n}"
            let already () : bool = false
            let alreadyList () : int list = []
            let listed x = [ x; 1 ]
            let computed x = [ for y in 1 .. x -> y ]
            let whole (xs: int list) = xs
            let alreadyDefault () : System.Guid = Unchecked.defaultof<_>
            let unitIf a = if a then printfn "a"
            let parameterless = System.Guid.NewGuid()
            type C(x: int) =
                member _.Method(y: int) = x + y
                member _.Property = x + 1
                member _.Curried (a: int) (b: int) = a + b
                static member Shared(y: string) = y.Trim()
            let curried (a: int) (b: int) (c: int) = a + b + c
            """,
            """
            return.default: f () -> Unchecked.defaultof<_>
            return.default: f () -> Unchecked.defaultof<_>
            return.default: f () -> Unchecked.defaultof<_>
            return.default: f () -> Unchecked.defaultof<_>
            return.default: f () + 1 -> Unchecked.defaultof<_>
            return.default: f () -> Unchecked.defaultof<_>
            return.default: f () + 1 -> Unchecked.defaultof<_>
            return.default: f () -> Unchecked.defaultof<_>
            return.default: f () + 1 -> Unchecked.defaultof<_>
            return.default: f () -> Unchecked.defaultof<_>
            return.default: f () -> Unchecked.defaultof<_>
            return.default: f () -> Unchecked.defaultof<_>
            return.empty-collection: xs -> []
            return.default: x + y -> Unchecked.defaultof<_>
            return.default: x + 1 -> Unchecked.defaultof<_>
            return.default: a + b -> Unchecked.defaultof<_>
            return.empty-string: y.Trim() -> ""
            return.default: a + b + c -> Unchecked.defaultof<_>
            """,
            "return.*");

    [Fact]
    public void The_returns_of_tasks_and_async_are_replaced() =>
        FSharpCode.HasMutants(
            """
            module M
            open System.Threading.Tasks
            let single (f: unit -> int) = task { return f () }
            let background (f: unit -> int) = backgroundTask { return f () }
            let workflow (f: unit -> string) = async { return f () }
            let sequential (f: unit -> int) = task {
                printfn "a"
                return f () }
            let local (f: unit -> int) = task {
                let x = 1
                let! y = Task.FromResult 1
                return f () }
            let branches a (f: unit -> int) = task { if a then return f () else return f () + 1 }
            let matches a (f: unit -> int) = task {
                match a with
                | 1 -> return f ()
                | _ -> return f () + 1 }
            let from (t: Task<int>) = task { return! t }
            let nothing () = task { printfn "a" }
            let sequence (f: unit -> int) = seq { yield f () }
            let nested a (f: unit -> int) = task { return (if a then f () else 2) }
            let lonely (f: unit -> int) = task { if f () > 1 then return () }
            let valueTask (f: unit -> int) : ValueTask<int> = ValueTask<int>(f ())
            """,
            """
            return.default: f () -> Unchecked.defaultof<_>
            return.default: f () -> Unchecked.defaultof<_>
            return.empty-string: f () -> ""
            return.default: f () -> Unchecked.defaultof<_>
            return.default: f () -> Unchecked.defaultof<_>
            return.default: f () -> Unchecked.defaultof<_>
            return.default: f () + 1 -> Unchecked.defaultof<_>
            return.default: f () -> Unchecked.defaultof<_>
            return.default: f () + 1 -> Unchecked.defaultof<_>
            return.empty-collection: seq { yield f () } -> Seq.empty
            return.default: f () -> Unchecked.defaultof<_>
            return.default: ValueTask<int>(f ()) -> Unchecked.defaultof<_>
            """,
            "return.*");

    [Fact]
    public void A_block_can_end_with_the_file_or_a_comment() =>
        FSharpCode.HasMutants(
            """
            module M
            let xs = [
                yield 1
                yield 2 ]
            """,
            """
            statement.remove-yield-return: yield 1 -> () [statement] [once]
            statement.remove-yield-return: yield 2 -> () [statement] [once]
            """,
            "statement.*", "block.*");

    [Fact]
    public void Comments_after_a_statement() =>
        FSharpCode.HasMutants(
            """
            module M
            let f g = seq {
                yield 1 // one
                yield 2 (* two *)
                yield 3 / 1
                match g with
                | 1 -> yield 1
                | _ -> yield 2 // two
                match g with
                | 1 -> yield 1
                | _ -> yield 2 (* two *)
                yield 4 }
            """,
            """
            block.remove: yield 1 // one\n    yield 2 (* two *)\n    yield 3 / 1\n    match g with\n    | 1 -> yield 1\n    | _ -> yield 2 // two\n    match g with\n    | 1 -> yield 1\n    | _ -> yield 2 (* two *)\n    yield 4 -> () [statement]
            statement.remove-yield-return: yield 1 -> () [statement]
            statement.remove-yield-return: yield 3 / 1 -> () [statement]
            statement.remove-yield-return: yield 1 -> () [statement]
            statement.remove-yield-return: yield 2 -> () [statement]
            statement.remove-yield-return: yield 1 -> () [statement]
            statement.remove-yield-return: yield 4 -> () [statement]
            """,
            "statement.*", "block.*");

    [Fact]
    public void Nested_alternatives_combine_too() =>
        FSharpCode.HasMutants(
            """
            module M
            let a (o: obj) =
                match o with
                | :? string | ((:? int) | (:? float)) -> 1
                | _ -> 2
            let (|Two|_|) (n: int) (o: int) = if o = n then Some n else None
            let b o =
                match o with
                | Two 1 x & Two 2 y -> x
                | Two 1 _ & Two 2 _ -> 1
                | _ -> 2
            """,
            """
            pattern.or-to-and: match o with\n    | :? string | ((:? int) | (:? float)) -> 1\n    | _ -> 2 -> match o with\n    | :? string | ((:? int) & (:? float)) -> 1\n    | _ -> 2
            pattern.or-to-and: match o with\n    | :? string | ((:? int) | (:? float)) -> 1\n    | _ -> 2 -> match o with\n    | :? string & ((:? int) | (:? float)) -> 1\n    | _ -> 2
            pattern.and-to-or: match o with\n    | Two 1 x & Two 2 y -> x\n    | Two 1 _ & Two 2 _ -> 1\n    | _ -> 2 -> match o with\n    | Two 1 x & Two 2 y -> x\n    | Two 1 _ | Two 2 _ -> 1\n    | _ -> 2
            """,
            "pattern.*");

    [Fact]
    public void A_guard_that_hangs_back_is_not_moved() =>
        FSharpCode.HasMutants(
            """
            module M
            let a x (y: bool) z =
                match x with
                | 1 when (y
              && z) -> 1
                | _ -> 2
            """,
            "",
            "switch.*", "logic.*");

    [Fact]
    public void Qualified_empty_values_are_left() =>
        FSharpCode.HasMutants(
            """
            module M
            let a (x: int) : int option = if x > 0 then Some x else Option.None
            let b (x: int) : int voption = if x > 0 then ValueSome x else ValueOption.ValueNone
            let c (x: int) : int list = if x > 0 then [ x ] else List.empty
            let d (x: int) : Set<int> = if x > 0 then set [ x ] else Set.empty
            let e (x: int) : int list = if x > 0 then [ x ] else List.Empty
            let f (x: int) : string = if x > 0 then "a" else System.String.Empty
            """,
            """
            return.default: Some x -> None
            return.default: ValueSome x -> ValueNone
            return.empty-collection: set [ x ] -> Set.empty
            """,
            "return.*");

    [Fact]
    public void Arrays_with_two_dimensions_have_no_empty_literal() =>
        FSharpCode.HasMutants(
            """
            module M
            let line (row: int[]) = row
            let grid (table: int[,]) = table
            """,
            "return.empty-collection: row -> [||]",
            "return.*");

    [Fact]
    public void Functions_and_members_of_every_shape_return_a_value() =>
        FSharpCode.HasMutants(
            """
            module M
            type T() =
                member _.F: int -> int = fun n -> n
                member _.G (n: int) : int = n
                member _.H (n: int, m: int) : bool = n > m
                member _.I (n: int) (m: int) : int = n
                static member J (n: int) (m: int) : int option = Some m
                static member (+) (a: T, b: T) : int = 1
            let f: int -> int -> int = fun a b -> a
            let g (n: int) : int -> int = fun a -> n
            type Next = int -> int
            let h (n: int) : Next = fun a -> n
            let i (n: int) = id
            """,
            """
            return.default: n -> Unchecked.defaultof<_>
            return.default: n > m -> false
            return.default: n -> Unchecked.defaultof<_>
            return.default: Some m -> None
            """,
            "return.*");

    [Fact]
    public void A_match_that_shares_its_last_line_stays() =>
        FSharpCode.HasMutants(
            """
            module M
            let f (g: obj) = seq {
                match g with
                | :? string | :? int -> yield 1
                | _ -> yield 2 (* two *)
                match g with
                | :? string | :? int -> yield 1
                | _ -> yield 2 // two
                yield 4 }
            """,
            "pattern.or-to-and: match g with\\n    | :? string | :? int -> yield 1\\n    | _ -> yield 2 -> match g with\\n    | :? string & :? int -> yield 1\\n    | _ -> yield 2 [statement]",
            "pattern.*");

    [Fact]
    public void Getters_and_setters_of_one_property_have_their_own_type() =>
        FSharpCode.HasMutants(
            """
            module M
            type T() =
                let mutable v = 0
                member _.Q with get () = v and set x = v <- x
                member _.R with set x = v <- x and get () = v + 1
                member _.Item with get (i: int) = i and set (i: int) (x: int) = v <- x
            """,
            """
            return.default: v -> Unchecked.defaultof<_>
            statement.remove-expression: v <- x -> ()
            statement.remove-expression: v <- x -> ()
            return.default: v + 1 -> Unchecked.defaultof<_>
            return.default: i -> Unchecked.defaultof<_>
            statement.remove-expression: v <- x -> ()
            """,
            "return.*", "statement.*");
}
