namespace MutateNet.FSharp.Tests;

/// <summary>Functions and methods that swap with another: every mutant of small sources.</summary>
public sealed class SwapMutantTests
{
    [Fact]
    public void List_functions_swap() =>
        FSharpCode.HasMutants(
            """
            module M
            let head' (big: int -> bool) (xs: int list) (fs: float list) = List.head xs
            let last' (big: int -> bool) (xs: int list) (fs: float list) = List.last xs
            let tryHead' (big: int -> bool) (xs: int list) (fs: float list) = List.tryHead xs
            let tryLast' (big: int -> bool) (xs: int list) (fs: float list) = List.tryLast xs
            let find' (big: int -> bool) (xs: int list) (fs: float list) = List.find big xs
            let findBack' (big: int -> bool) (xs: int list) (fs: float list) = List.findBack big xs
            let tryFind' (big: int -> bool) (xs: int list) (fs: float list) = List.tryFind big xs
            let tryFindBack' (big: int -> bool) (xs: int list) (fs: float list) = List.tryFindBack big xs
            let exists' (big: int -> bool) (xs: int list) (fs: float list) = List.exists big xs
            let forall' (big: int -> bool) (xs: int list) (fs: float list) = List.forall big xs
            let sortBy' (big: int -> bool) (xs: int list) (fs: float list) = List.sortBy id xs
            let sortByDescending' (big: int -> bool) (xs: int list) (fs: float list) = List.sortByDescending id xs
            let sort' (big: int -> bool) (xs: int list) (fs: float list) = List.sort xs
            let sortDescending' (big: int -> bool) (xs: int list) (fs: float list) = List.sortDescending xs
            let skip' (big: int -> bool) (xs: int list) (fs: float list) = List.skip 1 xs
            let take' (big: int -> bool) (xs: int list) (fs: float list) = List.take 1 xs
            let skipWhile' (big: int -> bool) (xs: int list) (fs: float list) = List.skipWhile big xs
            let takeWhile' (big: int -> bool) (xs: int list) (fs: float list) = List.takeWhile big xs
            let min' (big: int -> bool) (xs: int list) (fs: float list) = List.min xs
            let max' (big: int -> bool) (xs: int list) (fs: float list) = List.max xs
            let minBy' (big: int -> bool) (xs: int list) (fs: float list) = List.minBy id xs
            let maxBy' (big: int -> bool) (xs: int list) (fs: float list) = List.maxBy id xs
            let exactlyOne' (big: int -> bool) (xs: int list) (fs: float list) = List.exactlyOne xs
            let tryExactlyOne' (big: int -> bool) (xs: int list) (fs: float list) = List.tryExactlyOne xs
            let item' (big: int -> bool) (xs: int list) (fs: float list) = List.item 1 xs
            let tryItem' (big: int -> bool) (xs: int list) (fs: float list) = List.tryItem 1 xs
            let sum' (big: int -> bool) (xs: int list) (fs: float list) = List.sum xs
            let sumBy' (big: int -> bool) (xs: int list) (fs: float list) = List.sumBy id xs
            let average' (big: int -> bool) (xs: int list) (fs: float list) = List.average fs
            let averageBy' (big: int -> bool) (xs: int list) (fs: float list) = List.averageBy float xs
            let length' (big: int -> bool) (xs: int list) (fs: float list) = List.length xs
            let distinct' (big: int -> bool) (xs: int list) (fs: float list) = List.distinct xs
            let rev' (big: int -> bool) (xs: int list) (fs: float list) = List.rev xs
            let append' (big: int -> bool) (xs: int list) (fs: float list) = List.append xs xs
            let except' (big: int -> bool) (xs: int list) (fs: float list) = List.except xs xs
            """,
            """
            linq.first-to-last: List.head -> List.last
            linq.first-to-firstordefault: List.head -> (fun xs -> match List.tryHead xs with Some x -> x | None -> Unchecked.defaultof<_>)
            linq.last-to-first: List.last -> List.head
            linq.last-to-lastordefault: List.last -> (fun xs -> match List.tryLast xs with Some x -> x | None -> Unchecked.defaultof<_>)
            linq.firstordefault-to-lastordefault: List.tryHead -> List.tryLast
            linq.firstordefault-to-first: List.tryHead -> (fun xs -> Some (List.head xs))
            linq.lastordefault-to-firstordefault: List.tryLast -> List.tryHead
            linq.lastordefault-to-last: List.tryLast -> (fun xs -> Some (List.last xs))
            linq.first-to-last: List.find -> List.findBack
            linq.first-to-firstordefault: List.find -> (fun f xs -> match List.tryFind f xs with Some x -> x | None -> Unchecked.defaultof<_>)
            linq.last-to-first: List.findBack -> List.find
            linq.firstordefault-to-lastordefault: List.tryFind -> List.tryFindBack
            linq.firstordefault-to-first: List.tryFind -> (fun f xs -> Some (List.find f xs))
            linq.lastordefault-to-firstordefault: List.tryFindBack -> List.tryFind
            linq.any-to-all: List.exists -> List.forall
            linq.all-to-any: List.forall -> List.exists
            linq.orderby-to-orderbydescending: List.sortBy -> List.sortByDescending
            linq.orderbydescending-to-orderby: List.sortByDescending -> List.sortBy
            linq.order-to-orderdescending: List.sort -> List.sortDescending
            linq.orderdescending-to-order: List.sortDescending -> List.sort
            linq.skip-to-take: List.skip -> List.take
            linq.take-to-skip: List.take -> List.skip
            linq.skipwhile-to-takewhile: List.skipWhile -> List.takeWhile
            linq.takewhile-to-skipwhile: List.takeWhile -> List.skipWhile
            linq.min-to-max: List.min -> List.max
            linq.max-to-min: List.max -> List.min
            linq.minby-to-maxby: List.minBy -> List.maxBy
            linq.maxby-to-minby: List.maxBy -> List.minBy
            linq.single-to-singleordefault: List.exactlyOne -> (fun xs -> match List.tryExactlyOne xs with Some x -> x | None -> Unchecked.defaultof<_>)
            linq.singleordefault-to-single: List.tryExactlyOne -> (fun xs -> Some (List.exactlyOne xs))
            linq.elementat-to-elementatordefault: List.item -> (fun i xs -> match List.tryItem i xs with Some x -> x | None -> Unchecked.defaultof<_>)
            linq.elementatordefault-to-elementat: List.tryItem -> (fun i xs -> Some (List.item i xs))
            linq.sum-to-max: List.sum -> List.max
            linq.sum-to-max: List.sumBy -> (fun f xs -> List.max (List.map f xs))
            linq.average-to-min: List.average -> List.min
            linq.average-to-min: List.averageBy -> (fun f xs -> List.min (List.map f xs))
            linq.count-to-sum: List.length -> (fun xs -> int (List.sum xs))
            linq.remove-distinct: List.distinct -> List.map id
            linq.remove-reverse: List.rev -> List.map id
            linq.concat-to-except: List.append -> (fun xs ys -> List.except ys xs)
            linq.except-to-concat: List.except -> (fun xs ys -> List.append ys (List.ofSeq xs))
            """,
            "linq.*");

    [Fact]
    public void Seq_functions_swap() =>
        FSharpCode.HasMutants(
            """
            module M
            let head' (big: int -> bool) (xs: int seq) (fs: float seq) = Seq.head xs
            let last' (big: int -> bool) (xs: int seq) (fs: float seq) = Seq.last xs
            let tryHead' (big: int -> bool) (xs: int seq) (fs: float seq) = Seq.tryHead xs
            let tryLast' (big: int -> bool) (xs: int seq) (fs: float seq) = Seq.tryLast xs
            let find' (big: int -> bool) (xs: int seq) (fs: float seq) = Seq.find big xs
            let findBack' (big: int -> bool) (xs: int seq) (fs: float seq) = Seq.findBack big xs
            let tryFind' (big: int -> bool) (xs: int seq) (fs: float seq) = Seq.tryFind big xs
            let tryFindBack' (big: int -> bool) (xs: int seq) (fs: float seq) = Seq.tryFindBack big xs
            let exists' (big: int -> bool) (xs: int seq) (fs: float seq) = Seq.exists big xs
            let forall' (big: int -> bool) (xs: int seq) (fs: float seq) = Seq.forall big xs
            let sortBy' (big: int -> bool) (xs: int seq) (fs: float seq) = Seq.sortBy id xs
            let sortByDescending' (big: int -> bool) (xs: int seq) (fs: float seq) = Seq.sortByDescending id xs
            let sort' (big: int -> bool) (xs: int seq) (fs: float seq) = Seq.sort xs
            let sortDescending' (big: int -> bool) (xs: int seq) (fs: float seq) = Seq.sortDescending xs
            let skip' (big: int -> bool) (xs: int seq) (fs: float seq) = Seq.skip 1 xs
            let take' (big: int -> bool) (xs: int seq) (fs: float seq) = Seq.take 1 xs
            let skipWhile' (big: int -> bool) (xs: int seq) (fs: float seq) = Seq.skipWhile big xs
            let takeWhile' (big: int -> bool) (xs: int seq) (fs: float seq) = Seq.takeWhile big xs
            let min' (big: int -> bool) (xs: int seq) (fs: float seq) = Seq.min xs
            let max' (big: int -> bool) (xs: int seq) (fs: float seq) = Seq.max xs
            let minBy' (big: int -> bool) (xs: int seq) (fs: float seq) = Seq.minBy id xs
            let maxBy' (big: int -> bool) (xs: int seq) (fs: float seq) = Seq.maxBy id xs
            let exactlyOne' (big: int -> bool) (xs: int seq) (fs: float seq) = Seq.exactlyOne xs
            let tryExactlyOne' (big: int -> bool) (xs: int seq) (fs: float seq) = Seq.tryExactlyOne xs
            let item' (big: int -> bool) (xs: int seq) (fs: float seq) = Seq.item 1 xs
            let tryItem' (big: int -> bool) (xs: int seq) (fs: float seq) = Seq.tryItem 1 xs
            let sum' (big: int -> bool) (xs: int seq) (fs: float seq) = Seq.sum xs
            let sumBy' (big: int -> bool) (xs: int seq) (fs: float seq) = Seq.sumBy id xs
            let average' (big: int -> bool) (xs: int seq) (fs: float seq) = Seq.average fs
            let averageBy' (big: int -> bool) (xs: int seq) (fs: float seq) = Seq.averageBy float xs
            let length' (big: int -> bool) (xs: int seq) (fs: float seq) = Seq.length xs
            let distinct' (big: int -> bool) (xs: int seq) (fs: float seq) = Seq.distinct xs
            let rev' (big: int -> bool) (xs: int seq) (fs: float seq) = Seq.rev xs
            let append' (big: int -> bool) (xs: int seq) (fs: float seq) = Seq.append xs xs
            let except' (big: int -> bool) (xs: int seq) (fs: float seq) = Seq.except xs xs
            """,
            """
            linq.first-to-last: Seq.head -> Seq.last
            linq.first-to-firstordefault: Seq.head -> (fun xs -> match Seq.tryHead xs with Some x -> x | None -> Unchecked.defaultof<_>)
            linq.last-to-first: Seq.last -> Seq.head
            linq.last-to-lastordefault: Seq.last -> (fun xs -> match Seq.tryLast xs with Some x -> x | None -> Unchecked.defaultof<_>)
            linq.firstordefault-to-lastordefault: Seq.tryHead -> Seq.tryLast
            linq.firstordefault-to-first: Seq.tryHead -> (fun xs -> Some (Seq.head xs))
            linq.lastordefault-to-firstordefault: Seq.tryLast -> Seq.tryHead
            linq.lastordefault-to-last: Seq.tryLast -> (fun xs -> Some (Seq.last xs))
            linq.first-to-last: Seq.find -> Seq.findBack
            linq.first-to-firstordefault: Seq.find -> (fun f xs -> match Seq.tryFind f xs with Some x -> x | None -> Unchecked.defaultof<_>)
            linq.last-to-first: Seq.findBack -> Seq.find
            linq.firstordefault-to-lastordefault: Seq.tryFind -> Seq.tryFindBack
            linq.firstordefault-to-first: Seq.tryFind -> (fun f xs -> Some (Seq.find f xs))
            linq.lastordefault-to-firstordefault: Seq.tryFindBack -> Seq.tryFind
            linq.any-to-all: Seq.exists -> Seq.forall
            linq.all-to-any: Seq.forall -> Seq.exists
            linq.orderby-to-orderbydescending: Seq.sortBy -> Seq.sortByDescending
            linq.orderbydescending-to-orderby: Seq.sortByDescending -> Seq.sortBy
            linq.order-to-orderdescending: Seq.sort -> Seq.sortDescending
            linq.orderdescending-to-order: Seq.sortDescending -> Seq.sort
            linq.skip-to-take: Seq.skip -> Seq.take
            linq.take-to-skip: Seq.take -> Seq.skip
            linq.skipwhile-to-takewhile: Seq.skipWhile -> Seq.takeWhile
            linq.takewhile-to-skipwhile: Seq.takeWhile -> Seq.skipWhile
            linq.min-to-max: Seq.min -> Seq.max
            linq.max-to-min: Seq.max -> Seq.min
            linq.minby-to-maxby: Seq.minBy -> Seq.maxBy
            linq.maxby-to-minby: Seq.maxBy -> Seq.minBy
            linq.single-to-singleordefault: Seq.exactlyOne -> (fun xs -> match Seq.tryExactlyOne xs with Some x -> x | None -> Unchecked.defaultof<_>)
            linq.singleordefault-to-single: Seq.tryExactlyOne -> (fun xs -> Some (Seq.exactlyOne xs))
            linq.elementat-to-elementatordefault: Seq.item -> (fun i xs -> match Seq.tryItem i xs with Some x -> x | None -> Unchecked.defaultof<_>)
            linq.elementatordefault-to-elementat: Seq.tryItem -> (fun i xs -> Some (Seq.item i xs))
            linq.sum-to-max: Seq.sum -> Seq.max
            linq.sum-to-max: Seq.sumBy -> (fun f xs -> Seq.max (Seq.map f xs))
            linq.average-to-min: Seq.average -> Seq.min
            linq.average-to-min: Seq.averageBy -> (fun f xs -> Seq.min (Seq.map f xs))
            linq.count-to-sum: Seq.length -> (fun xs -> int (Seq.sum xs))
            linq.remove-distinct: Seq.distinct -> Seq.map id
            linq.remove-reverse: Seq.rev -> Seq.map id
            linq.concat-to-except: Seq.append -> (fun xs ys -> Seq.except ys xs)
            linq.except-to-concat: Seq.except -> (fun xs ys -> Seq.append ys xs)
            """,
            "linq.*");

    [Fact]
    public void Array_functions_swap() =>
        FSharpCode.HasMutants(
            """
            module M
            let head' (big: int -> bool) (xs: int[]) (fs: float[]) = Array.head xs
            let last' (big: int -> bool) (xs: int[]) (fs: float[]) = Array.last xs
            let tryHead' (big: int -> bool) (xs: int[]) (fs: float[]) = Array.tryHead xs
            let tryLast' (big: int -> bool) (xs: int[]) (fs: float[]) = Array.tryLast xs
            let find' (big: int -> bool) (xs: int[]) (fs: float[]) = Array.find big xs
            let findBack' (big: int -> bool) (xs: int[]) (fs: float[]) = Array.findBack big xs
            let tryFind' (big: int -> bool) (xs: int[]) (fs: float[]) = Array.tryFind big xs
            let tryFindBack' (big: int -> bool) (xs: int[]) (fs: float[]) = Array.tryFindBack big xs
            let exists' (big: int -> bool) (xs: int[]) (fs: float[]) = Array.exists big xs
            let forall' (big: int -> bool) (xs: int[]) (fs: float[]) = Array.forall big xs
            let sortBy' (big: int -> bool) (xs: int[]) (fs: float[]) = Array.sortBy id xs
            let sortByDescending' (big: int -> bool) (xs: int[]) (fs: float[]) = Array.sortByDescending id xs
            let sort' (big: int -> bool) (xs: int[]) (fs: float[]) = Array.sort xs
            let sortDescending' (big: int -> bool) (xs: int[]) (fs: float[]) = Array.sortDescending xs
            let skip' (big: int -> bool) (xs: int[]) (fs: float[]) = Array.skip 1 xs
            let take' (big: int -> bool) (xs: int[]) (fs: float[]) = Array.take 1 xs
            let skipWhile' (big: int -> bool) (xs: int[]) (fs: float[]) = Array.skipWhile big xs
            let takeWhile' (big: int -> bool) (xs: int[]) (fs: float[]) = Array.takeWhile big xs
            let min' (big: int -> bool) (xs: int[]) (fs: float[]) = Array.min xs
            let max' (big: int -> bool) (xs: int[]) (fs: float[]) = Array.max xs
            let minBy' (big: int -> bool) (xs: int[]) (fs: float[]) = Array.minBy id xs
            let maxBy' (big: int -> bool) (xs: int[]) (fs: float[]) = Array.maxBy id xs
            let exactlyOne' (big: int -> bool) (xs: int[]) (fs: float[]) = Array.exactlyOne xs
            let tryExactlyOne' (big: int -> bool) (xs: int[]) (fs: float[]) = Array.tryExactlyOne xs
            let item' (big: int -> bool) (xs: int[]) (fs: float[]) = Array.item 1 xs
            let tryItem' (big: int -> bool) (xs: int[]) (fs: float[]) = Array.tryItem 1 xs
            let sum' (big: int -> bool) (xs: int[]) (fs: float[]) = Array.sum xs
            let sumBy' (big: int -> bool) (xs: int[]) (fs: float[]) = Array.sumBy id xs
            let average' (big: int -> bool) (xs: int[]) (fs: float[]) = Array.average fs
            let averageBy' (big: int -> bool) (xs: int[]) (fs: float[]) = Array.averageBy float xs
            let length' (big: int -> bool) (xs: int[]) (fs: float[]) = Array.length xs
            let distinct' (big: int -> bool) (xs: int[]) (fs: float[]) = Array.distinct xs
            let rev' (big: int -> bool) (xs: int[]) (fs: float[]) = Array.rev xs
            let append' (big: int -> bool) (xs: int[]) (fs: float[]) = Array.append xs xs
            let except' (big: int -> bool) (xs: int[]) (fs: float[]) = Array.except xs xs
            """,
            """
            linq.first-to-last: Array.head -> Array.last
            linq.first-to-firstordefault: Array.head -> (fun xs -> match Array.tryHead xs with Some x -> x | None -> Unchecked.defaultof<_>)
            linq.last-to-first: Array.last -> Array.head
            linq.last-to-lastordefault: Array.last -> (fun xs -> match Array.tryLast xs with Some x -> x | None -> Unchecked.defaultof<_>)
            linq.firstordefault-to-lastordefault: Array.tryHead -> Array.tryLast
            linq.firstordefault-to-first: Array.tryHead -> (fun xs -> Some (Array.head xs))
            linq.lastordefault-to-firstordefault: Array.tryLast -> Array.tryHead
            linq.lastordefault-to-last: Array.tryLast -> (fun xs -> Some (Array.last xs))
            linq.first-to-last: Array.find -> Array.findBack
            linq.first-to-firstordefault: Array.find -> (fun f xs -> match Array.tryFind f xs with Some x -> x | None -> Unchecked.defaultof<_>)
            linq.last-to-first: Array.findBack -> Array.find
            linq.firstordefault-to-lastordefault: Array.tryFind -> Array.tryFindBack
            linq.firstordefault-to-first: Array.tryFind -> (fun f xs -> Some (Array.find f xs))
            linq.lastordefault-to-firstordefault: Array.tryFindBack -> Array.tryFind
            linq.any-to-all: Array.exists -> Array.forall
            linq.all-to-any: Array.forall -> Array.exists
            linq.orderby-to-orderbydescending: Array.sortBy -> Array.sortByDescending
            linq.orderbydescending-to-orderby: Array.sortByDescending -> Array.sortBy
            linq.order-to-orderdescending: Array.sort -> Array.sortDescending
            linq.orderdescending-to-order: Array.sortDescending -> Array.sort
            linq.skip-to-take: Array.skip -> Array.take
            linq.take-to-skip: Array.take -> Array.skip
            linq.skipwhile-to-takewhile: Array.skipWhile -> Array.takeWhile
            linq.takewhile-to-skipwhile: Array.takeWhile -> Array.skipWhile
            linq.min-to-max: Array.min -> Array.max
            linq.max-to-min: Array.max -> Array.min
            linq.minby-to-maxby: Array.minBy -> Array.maxBy
            linq.maxby-to-minby: Array.maxBy -> Array.minBy
            linq.single-to-singleordefault: Array.exactlyOne -> (fun xs -> match Array.tryExactlyOne xs with Some x -> x | None -> Unchecked.defaultof<_>)
            linq.singleordefault-to-single: Array.tryExactlyOne -> (fun xs -> Some (Array.exactlyOne xs))
            linq.elementat-to-elementatordefault: Array.item -> (fun i xs -> match Array.tryItem i xs with Some x -> x | None -> Unchecked.defaultof<_>)
            linq.elementatordefault-to-elementat: Array.tryItem -> (fun i xs -> Some (Array.item i xs))
            linq.sum-to-max: Array.sum -> Array.max
            linq.sum-to-max: Array.sumBy -> (fun f xs -> Array.max (Array.map f xs))
            linq.average-to-min: Array.average -> Array.min
            linq.average-to-min: Array.averageBy -> (fun f xs -> Array.min (Array.map f xs))
            linq.count-to-sum: Array.length -> (fun xs -> int (Array.sum xs))
            linq.remove-distinct: Array.distinct -> Array.map id
            linq.remove-reverse: Array.rev -> Array.map id
            linq.concat-to-except: Array.append -> (fun xs ys -> Array.except ys xs)
            linq.except-to-concat: Array.except -> (fun xs ys -> Array.append ys (Array.ofSeq xs))
            """,
            "linq.*");

    [Fact]
    public void The_type_of_the_elements_decides_what_fits() =>
        FSharpCode.HasMutants(
            """
            module M
            type R = { A: int }
            let texts (xs: string list) = List.length xs, List.sumBy String.length xs
            let records (xs: R list) = List.length xs
            let numbers (xs: decimal list) = List.length xs
            let generic (xs: 'a list) = List.length xs, List.append xs xs, List.except xs xs
            let inline total (xs: ^a list) = List.sum xs
            let opened (xs: int list) = Microsoft.FSharp.Collections.List.head xs
            let passed (xss: int list list) = List.map List.head xss
            let own = let head = 1 in head
            """,
            """
            linq.sum-to-max: List.sumBy -> (fun f xs -> List.max (List.map f xs))
            linq.count-to-sum: List.length -> (fun xs -> int (List.sum xs))
            linq.except-to-concat: List.except -> (fun xs ys -> List.append ys (List.ofSeq xs))
            linq.first-to-last: Microsoft.FSharp.Collections.List.head -> Microsoft.FSharp.Collections.List.last
            linq.first-to-firstordefault: Microsoft.FSharp.Collections.List.head -> (fun xs -> match Microsoft.FSharp.Collections.List.tryHead xs with Some x -> x | None -> Unchecked.defaultof<_>)
            linq.first-to-last: List.head -> List.last
            linq.first-to-firstordefault: List.head -> (fun xs -> match List.tryHead xs with Some x -> x | None -> Unchecked.defaultof<_>)
            """,
            "linq.*");

    [Fact]
    public void Functions_of_sets_maps_and_strings_swap() =>
        FSharpCode.HasMutants(
            """
            module M
            let a (x: Set<int>) y = Set.union x y
            let b (x: Set<int>) y = Set.intersect x y
            let c (x: Set<int>) = Set.exists (fun i -> i = 1) x
            let d (x: Set<int>) = Set.forall (fun i -> i = 1) x
            let e (x: Map<int, int>) = Map.exists (fun k v -> k = v) x
            let f (x: Map<int, int>) = Map.forall (fun k v -> k = v) x
            let g (x: string) = String.exists (fun c -> c = 'a') x
            let h (x: string) = String.forall (fun c -> c = 'a') x
            """,
            """
            linq.union-to-intersect: Set.union -> Set.intersect
            linq.intersect-to-union: Set.intersect -> Set.union
            linq.any-to-all: Set.exists -> Set.forall
            linq.all-to-any: Set.forall -> Set.exists
            linq.any-to-all: Map.exists -> Map.forall
            linq.all-to-any: Map.forall -> Map.exists
            linq.any-to-all: String.exists -> String.forall
            linq.all-to-any: String.forall -> String.exists
            """,
            "linq.*");

    [Fact]
    public void Fallback_values_are_dropped_or_always_used() =>
        FSharpCode.HasMutants(
            """
            module M
            let a x = defaultArg x 1
            let b x = Option.defaultValue 1 x
            let c x = Option.defaultWith (fun () -> 1) x
            let d x = ValueOption.defaultValue 1 x
            let e x = ValueOption.defaultWith (fun () -> 1) x
            let f (x: int option) = x |> Option.defaultValue 1
            let g (x: int option) = Option.isSome x
            """,
            """
            null.coalesce-left: defaultArg -> (fun a _ -> Option.get a)
            null.coalesce-right: defaultArg -> (fun _ b -> b)
            null.coalesce-left: Option.defaultValue -> (fun _ a -> Option.get a)
            null.coalesce-right: Option.defaultValue -> (fun b _ -> b)
            null.coalesce-left: Option.defaultWith -> (fun _ a -> Option.get a)
            null.coalesce-right: Option.defaultWith -> (fun b _ -> b ())
            null.coalesce-left: ValueOption.defaultValue -> (fun _ a -> ValueOption.get a)
            null.coalesce-right: ValueOption.defaultValue -> (fun b _ -> b)
            null.coalesce-left: ValueOption.defaultWith -> (fun _ a -> ValueOption.get a)
            null.coalesce-right: ValueOption.defaultWith -> (fun b _ -> b ())
            null.coalesce-left: Option.defaultValue -> (fun _ a -> Option.get a)
            null.coalesce-right: Option.defaultValue -> (fun b _ -> b)
            """,
            "null.*");

    [Fact]
    public void Math_functions_of_FSharp_Core_swap() =>
        FSharpCode.HasMutants(
            """
            module M
            let f (x: float) =
                floor x + ceil x + min x 1.0 + max x 1.0 + exp x + log x + sin x + cos x + tan x
                + sinh x + cosh x + tanh x + asin x + acos x + atan x + abs x
            """,
            """
            math.floor-to-ceiling: floor -> ceil
            math.ceiling-to-floor: ceil -> floor
            math.min-to-max: min -> max
            math.max-to-min: max -> min
            math.exp-to-log: exp -> log
            math.log-to-exp: log -> exp
            math.sin-to-sinh: sin -> sinh
            math.sin-to-cos: sin -> cos
            math.sin-to-tan: sin -> tan
            math.cos-to-cosh: cos -> cosh
            math.cos-to-sin: cos -> sin
            math.cos-to-tan: cos -> tan
            math.tan-to-tanh: tan -> tanh
            math.tan-to-cos: tan -> cos
            math.tan-to-sin: tan -> sin
            math.sinh-to-sin: sinh -> sin
            math.sinh-to-cosh: sinh -> cosh
            math.sinh-to-tanh: sinh -> tanh
            math.cosh-to-cos: cosh -> cos
            math.cosh-to-sinh: cosh -> sinh
            math.cosh-to-tanh: cosh -> tanh
            math.tanh-to-tan: tanh -> tan
            math.tanh-to-cosh: tanh -> cosh
            math.tanh-to-sinh: tanh -> sinh
            math.asin-to-acos: asin -> acos
            math.asin-to-atan: asin -> atan
            math.acos-to-asin: acos -> asin
            math.acos-to-atan: acos -> atan
            math.atan-to-acos: atan -> acos
            math.atan-to-asin: atan -> asin
            """,
            "math.*");

    [Fact]
    public void Math_methods_swap() =>
        FSharpCode.HasMutants(
            """
            module M
            open System
            let f (x: float) =
                Math.Floor x + Math.Ceiling x + Math.Min(x, 1.0) + Math.Max(x, 1.0) + Math.MinMagnitude(x, 1.0) + Math.MaxMagnitude(x, 1.0)
                + Math.Exp x + Math.Log x + Math.Log(x, 2.0) + Math.Pow(x, 2.0) + Math.Sin x + Math.Cos x + Math.Tan x + Math.Sinh x + Math.Cosh x + Math.Tanh x
                + Math.Asin x + Math.Acos x + Math.Atan x + Math.Asinh x + Math.Acosh x + Math.Atanh x + Math.BitIncrement x + Math.BitDecrement x
                + Math.ReciprocalEstimate x + Math.ReciprocalSqrtEstimate x + Math.Abs x
            let g (x: float32) = MathF.Pow(x, 2.0f) + MathF.Log x + MathF.Sin x
            let h (x: decimal) = Math.Floor x
            """,
            """
            math.floor-to-ceiling: Math.Floor x -> Math.Ceiling x
            math.ceiling-to-floor: Math.Ceiling x -> Math.Floor x
            math.min-to-max: Math.Min(x, 1.0) -> Math.Max(x, 1.0)
            math.max-to-min: Math.Max(x, 1.0) -> Math.Min(x, 1.0)
            math.minmagnitude-to-maxmagnitude: Math.MinMagnitude(x, 1.0) -> Math.MaxMagnitude(x, 1.0)
            math.maxmagnitude-to-minmagnitude: Math.MaxMagnitude(x, 1.0) -> Math.MinMagnitude(x, 1.0)
            math.exp-to-log: Math.Exp x -> Math.Log x
            math.log-to-exp: Math.Log x -> Math.Exp x
            math.log-to-pow: Math.Log(x, 2.0) -> Math.Pow(x, 2.0)
            math.pow-to-log: Math.Pow(x, 2.0) -> Math.Log(x, 2.0)
            math.sin-to-sinh: Math.Sin x -> Math.Sinh x
            math.sin-to-cos: Math.Sin x -> Math.Cos x
            math.sin-to-tan: Math.Sin x -> Math.Tan x
            math.cos-to-cosh: Math.Cos x -> Math.Cosh x
            math.cos-to-sin: Math.Cos x -> Math.Sin x
            math.cos-to-tan: Math.Cos x -> Math.Tan x
            math.tan-to-tanh: Math.Tan x -> Math.Tanh x
            math.tan-to-cos: Math.Tan x -> Math.Cos x
            math.tan-to-sin: Math.Tan x -> Math.Sin x
            math.sinh-to-sin: Math.Sinh x -> Math.Sin x
            math.sinh-to-cosh: Math.Sinh x -> Math.Cosh x
            math.sinh-to-tanh: Math.Sinh x -> Math.Tanh x
            math.cosh-to-cos: Math.Cosh x -> Math.Cos x
            math.cosh-to-sinh: Math.Cosh x -> Math.Sinh x
            math.cosh-to-tanh: Math.Cosh x -> Math.Tanh x
            math.tanh-to-tan: Math.Tanh x -> Math.Tan x
            math.tanh-to-cosh: Math.Tanh x -> Math.Cosh x
            math.tanh-to-sinh: Math.Tanh x -> Math.Sinh x
            math.asin-to-asinh: Math.Asin x -> Math.Asinh x
            math.asin-to-acos: Math.Asin x -> Math.Acos x
            math.asin-to-atan: Math.Asin x -> Math.Atan x
            math.acos-to-acosh: Math.Acos x -> Math.Acosh x
            math.acos-to-asin: Math.Acos x -> Math.Asin x
            math.acos-to-atan: Math.Acos x -> Math.Atan x
            math.atan-to-atanh: Math.Atan x -> Math.Atanh x
            math.atan-to-acos: Math.Atan x -> Math.Acos x
            math.atan-to-asin: Math.Atan x -> Math.Asin x
            math.asinh-to-asin: Math.Asinh x -> Math.Asin x
            math.asinh-to-acosh: Math.Asinh x -> Math.Acosh x
            math.asinh-to-atanh: Math.Asinh x -> Math.Atanh x
            math.acosh-to-acos: Math.Acosh x -> Math.Acos x
            math.acosh-to-asinh: Math.Acosh x -> Math.Asinh x
            math.acosh-to-atanh: Math.Acosh x -> Math.Atanh x
            math.atanh-to-atan: Math.Atanh x -> Math.Atan x
            math.atanh-to-acosh: Math.Atanh x -> Math.Acosh x
            math.atanh-to-asinh: Math.Atanh x -> Math.Asinh x
            math.bitincrement-to-bitdecrement: Math.BitIncrement x -> Math.BitDecrement x
            math.bitdecrement-to-bitincrement: Math.BitDecrement x -> Math.BitIncrement x
            math.reciprocalestimate-to-reciprocalsqrtestimate: Math.ReciprocalEstimate x -> Math.ReciprocalSqrtEstimate x
            math.reciprocalsqrtestimate-to-reciprocalestimate: Math.ReciprocalSqrtEstimate x -> Math.ReciprocalEstimate x
            math.reciprocalsqrtestimate-to-sqrt: Math.ReciprocalSqrtEstimate x -> Math.Sqrt x
            math.pow-to-log: MathF.Pow(x, 2.0f) -> MathF.Log(x, 2.0f)
            math.log-to-exp: MathF.Log x -> MathF.Exp x
            math.sin-to-sinh: MathF.Sin x -> MathF.Sinh x
            math.sin-to-cos: MathF.Sin x -> MathF.Cos x
            math.sin-to-tan: MathF.Sin x -> MathF.Tan x
            math.floor-to-ceiling: Math.Floor x -> Math.Ceiling x
            """,
            "math.*");

    [Fact]
    public void Linq_methods_swap() =>
        FSharpCode.HasMutants(
            """
            module M
            open System.Linq
            let f (big: int -> bool) (xs: int seq) (ys: int seq) =
                xs.First() |> ignore
                xs.Last() |> ignore
                xs.FirstOrDefault() |> ignore
                xs.LastOrDefault() |> ignore
                xs.Any big |> ignore
                xs.Any() |> ignore
                xs.All big |> ignore
                xs.OrderBy(id).ThenBy(id) |> ignore
                xs.OrderByDescending(id).ThenByDescending(id) |> ignore
                xs.Order() |> ignore
                xs.OrderDescending() |> ignore
                xs.Skip 1 |> ignore
                xs.Take 1 |> ignore
                xs.SkipWhile big |> ignore
                xs.TakeWhile big |> ignore
                xs.SkipLast 1 |> ignore
                xs.TakeLast 1 |> ignore
                xs.Min() |> ignore
                xs.Max() |> ignore
                xs.MinBy id |> ignore
                xs.MaxBy id |> ignore
                xs.Union ys |> ignore
                xs.Intersect ys |> ignore
                xs.Concat ys |> ignore
                xs.Except ys |> ignore
                xs.Prepend 1 |> ignore
                xs.Append 1 |> ignore
                xs.ElementAt 1 |> ignore
                xs.ElementAtOrDefault 1 |> ignore
                xs.Single() |> ignore
                xs.SingleOrDefault() |> ignore
                xs.Sum() |> ignore
                xs.Average() |> ignore
                xs.Count() |> ignore
                xs.Distinct() |> ignore
                xs.Reverse() |> ignore
                xs.Select id |> ignore
            """,
            """
            linq.first-to-last: xs.First() -> xs.Last()
            linq.first-to-firstordefault: xs.First() -> xs.FirstOrDefault()
            linq.last-to-first: xs.Last() -> xs.First()
            linq.last-to-lastordefault: xs.Last() -> xs.LastOrDefault()
            linq.firstordefault-to-lastordefault: xs.FirstOrDefault() -> xs.LastOrDefault()
            linq.firstordefault-to-first: xs.FirstOrDefault() -> xs.First()
            linq.lastordefault-to-firstordefault: xs.LastOrDefault() -> xs.FirstOrDefault()
            linq.lastordefault-to-last: xs.LastOrDefault() -> xs.Last()
            linq.any-to-all: xs.Any big -> xs.All big
            linq.all-to-any: xs.All big -> xs.Any big
            linq.thenby-to-thenbydescending: xs.OrderBy(id).ThenBy(id) -> xs.OrderBy(id).ThenByDescending(id)
            linq.orderby-to-orderbydescending: xs.OrderBy(id) -> xs.OrderByDescending(id)
            linq.thenbydescending-to-thenby: xs.OrderByDescending(id).ThenByDescending(id) -> xs.OrderByDescending(id).ThenBy(id)
            linq.orderbydescending-to-orderby: xs.OrderByDescending(id) -> xs.OrderBy(id)
            linq.order-to-orderdescending: xs.Order() -> xs.OrderDescending()
            linq.orderdescending-to-order: xs.OrderDescending() -> xs.Order()
            linq.skip-to-take: xs.Skip 1 -> xs.Take 1
            linq.take-to-skip: xs.Take 1 -> xs.Skip 1
            linq.skipwhile-to-takewhile: xs.SkipWhile big -> xs.TakeWhile big
            linq.takewhile-to-skipwhile: xs.TakeWhile big -> xs.SkipWhile big
            linq.skiplast-to-takelast: xs.SkipLast 1 -> xs.TakeLast 1
            linq.takelast-to-skiplast: xs.TakeLast 1 -> xs.SkipLast 1
            linq.min-to-max: xs.Min() -> xs.Max()
            linq.max-to-min: xs.Max() -> xs.Min()
            linq.minby-to-maxby: xs.MinBy id -> xs.MaxBy id
            linq.maxby-to-minby: xs.MaxBy id -> xs.MinBy id
            linq.union-to-intersect: xs.Union ys -> xs.Intersect ys
            linq.intersect-to-union: xs.Intersect ys -> xs.Union ys
            linq.concat-to-except: xs.Concat ys -> xs.Except ys
            linq.except-to-concat: xs.Except ys -> xs.Concat ys
            linq.prepend-to-append: xs.Prepend 1 -> xs.Append 1
            linq.append-to-prepend: xs.Append 1 -> xs.Prepend 1
            linq.elementat-to-elementatordefault: xs.ElementAt 1 -> xs.ElementAtOrDefault 1
            linq.elementatordefault-to-elementat: xs.ElementAtOrDefault 1 -> xs.ElementAt 1
            linq.single-to-singleordefault: xs.Single() -> xs.SingleOrDefault()
            linq.singleordefault-to-single: xs.SingleOrDefault() -> xs.Single()
            linq.sum-to-max: xs.Sum() -> xs.Max()
            linq.count-to-sum: xs.Count() -> xs.Sum()
            linq.remove-distinct: xs.Distinct() -> xs.AsEnumerable()
            linq.remove-reverse: xs.Reverse() -> xs.AsEnumerable()
            """,
            "linq.*");

    [Fact]
    public void The_arguments_and_elements_decide_which_linq_swaps_fit() =>
        FSharpCode.HasMutants(
            """
            module M
            open System.Linq
            open System.Collections.Generic
            let f (big: int -> bool) (xs: int seq) (fs: float32 seq) (ds: decimal seq) (ts: string seq) (comparer: IEqualityComparer<int>) (q: IQueryable<int>) =
                xs.Count big |> ignore
                ts.Count() |> ignore
                fs.Average() |> ignore
                ds.Average() |> ignore
                xs.FirstOrDefault big |> ignore
                xs.FirstOrDefault 5 |> ignore
                xs.FirstOrDefault(big, 5) |> ignore
                xs.LastOrDefault big |> ignore
                xs.LastOrDefault 5 |> ignore
                xs.SingleOrDefault big |> ignore
                xs.SingleOrDefault 5 |> ignore
                xs.Distinct comparer |> ignore
                xs.UnionBy(xs, (fun x -> x)) |> ignore
                ts.UnionBy(ts, (fun x -> x.Length)) |> ignore
                xs.IntersectBy(xs, (fun x -> x)) |> ignore
                ts.IntersectBy(xs, (fun x -> x.Length)) |> ignore
                q.Any() |> ignore
                q.Take 1 |> ignore
                q.FirstOrDefault() |> ignore
                q.FirstOrDefault(fun x -> x = 1) |> ignore
                q.FirstOrDefault 5 |> ignore
            """,
            """
            linq.average-to-min: fs.Average() -> fs.Min()
            linq.average-to-min: ds.Average() -> ds.Min()
            linq.firstordefault-to-lastordefault: xs.FirstOrDefault big -> xs.LastOrDefault big
            linq.firstordefault-to-first: xs.FirstOrDefault big -> xs.First big
            linq.firstordefault-to-lastordefault: xs.FirstOrDefault 5 -> xs.LastOrDefault 5
            linq.firstordefault-to-lastordefault: xs.FirstOrDefault(big, 5) -> xs.LastOrDefault(big, 5)
            linq.lastordefault-to-firstordefault: xs.LastOrDefault big -> xs.FirstOrDefault big
            linq.lastordefault-to-last: xs.LastOrDefault big -> xs.Last big
            linq.lastordefault-to-firstordefault: xs.LastOrDefault 5 -> xs.FirstOrDefault 5
            linq.singleordefault-to-single: xs.SingleOrDefault big -> xs.Single big
            linq.unionby-to-intersectby: xs.UnionBy(xs, (fun x -> x)) -> xs.IntersectBy(xs, (fun x -> x))
            linq.intersectby-to-unionby: xs.IntersectBy(xs, (fun x -> x)) -> xs.UnionBy(xs, (fun x -> x))
            linq.take-to-skip: q.Take 1 -> q.Skip 1
            linq.firstordefault-to-lastordefault: q.FirstOrDefault() -> q.LastOrDefault()
            linq.firstordefault-to-first: q.FirstOrDefault() -> q.First()
            linq.firstordefault-to-lastordefault: q.FirstOrDefault(fun x -> x = 1) -> q.LastOrDefault(fun x -> x = 1)
            linq.firstordefault-to-first: q.FirstOrDefault(fun x -> x = 1) -> q.First(fun x -> x = 1)
            linq.firstordefault-to-lastordefault: q.FirstOrDefault 5 -> q.LastOrDefault 5
            """,
            "linq.*");

    [Fact]
    public void A_function_swaps_with_its_type_arguments_and_module() =>
        FSharpCode.HasMutants(
            """
            module M
            let a xs = List.head<int> xs
            let b (x: float) = Operators.floor x
            let c (x: float) = Microsoft.FSharp.Core.Operators.ceil x
            let d (x: float) = floor x
            """,
            """
            math.floor-to-ceiling: Operators.floor -> Operators.ceil
            math.ceiling-to-floor: Microsoft.FSharp.Core.Operators.ceil -> Microsoft.FSharp.Core.Operators.floor
            math.floor-to-ceiling: floor -> ceil
            """,
            "linq.*", "math.*");
}
