/// Code in which every F# mutator finds something, in the layouts F# is written in. EveryMutatorTests compiles all of
/// its mutants and runs some of them.
module Everything

open System
open System.Collections.Concurrent
open System.Collections.Generic
open System.Globalization
open System.Linq
open System.Text.RegularExpressions
open System.Threading
open System.Threading.Tasks

type Customer = { Name: string; Age: int; Active: bool }

type Shape =
    | Circle of float
    | Square of float
    | Empty

type Settings() =
    member val Title = "" with get, set
    member val Size = 1 with get, set

type Counter(start: int) =
    let mutable count = start
    let listeners = ResizeArray<int -> unit>()

    member _.Count
        with get () = count
        and set (value: int) = count <- value

    member _.Listen(listener: int -> unit) = listeners.Add listener

    member this.Increment(?by: int, ?silent: bool) =
        let step = defaultArg by 1
        this.Count <- count + step

        if not (defaultArg silent false) then
            for listener in listeners do
                listener count
                listener step

    interface IDisposable with
        member _.Dispose() =
            count <- 0
            listeners.Clear()

let mutable journal: string list = []

// Operators
let arithmetic a b = (a + b) * (a - b) / 3 % 7
let signs (x: int) = -x + (+x)
let bits (a: int) b = ((a &&& b) ||| 3) ^^^ (a <<< 2) ^^^ (b >>> 1) ^^^ ~~~a
let compared (a: int) b = a < b || a <= b || a > b || a >= b
let sameDay (a: DateTime) (b: DateTime) = a = b
let differs (a: int) (b: int) = a <> b
let sameName (a: string) b = a = b
let checkedInt (x: int64) = Checked.int x
let checkedSum (a: int) (b: int) = Checked.(+) a b
let duration (a: DateTime) (b: DateTime) = a - b

let longCondition (a: int) b =
    if
        a > 0
        && b > 0
    then
        "both"
    else
        "not both"

// Literals and strings
let numbers () = [ 1.5; 0.0 ], 7L, 3M, 200uy, -4, 0
let texts name = $"Hello {name}", $"{1 + 2,10:N2} and {String.Empty}", "text", ""
let blank (s: string) = String.IsNullOrEmpty s || String.IsNullOrWhiteSpace(s)
let trimmed (s: string) = s.Trim().Length + s.Substring(1).Length
let letter (s: string) = s.ElementAt 0
let nothing: int list = []
let none: int[] = [||]
let some = [| 1; 2 |]
let cased (s: string) = s.ToUpper() + s.ToLowerInvariant() + s.TrimStart().PadLeft(3)
let found (s: string) = s.StartsWith "a" || s.EndsWith("b", StringComparison.Ordinal) || s.IndexOf('c') > 0
let multiLineText =
    """first
second"""

// Regular expressions
let word = Regex(@"^\w+[a-z]{2,3}(x|y)$")
let hasDigits (s: string) = Regex.IsMatch(s, "\\d+(?=a)", RegexOptions.IgnoreCase ||| RegexOptions.Compiled)

// Functions
let first (xs: int list) = List.head xs + List.last xs + (xs |> List.find (fun x -> x > 1)) + List.item 1 xs
let tryFirst (xs: int list) = List.tryHead xs, List.tryLast xs, List.tryFind (fun x -> x > 1) xs, List.tryItem 1 xs
let only (xs: int list) = List.exactlyOne xs, List.tryExactlyOne xs
let ordered (people: Customer list) =
    people
    |> List.filter (fun p -> p.Active)
    |> List.sortBy (fun p -> p.Name)
    |> List.map (fun p ->
        let initial = p.Name.Substring(0, 1)
        initial + "." + string p.Age)

let totals (xs: int list) = List.sum xs + List.length xs + List.sumBy (fun x -> x * 2) xs
let averages (xs: float list) = List.average xs + List.averageBy (fun x -> x + 1.0) xs
let extremes (people: Customer seq) = (people |> Seq.minBy (fun p -> p.Age)).Age, people |> Seq.map (fun p -> p.Age) |> Seq.max
let combined (a: int list) b = List.append a b |> List.distinct |> List.rev |> List.except [ 1 ]
let fromList (xs: ResizeArray<int>) = Seq.head xs + (xs |> Seq.skip 1 |> Seq.length) + Seq.sum xs
let anyBig (xs: int[]) = Array.exists (fun x -> x > 10) xs || Array.forall (fun x -> x > 5) xs
let sets (a: Set<int>) b = Set.union a b, Set.intersect a b
let generic xs = List.head xs, List.append xs xs, List.length xs
let fallback (x: int option) = Option.defaultValue 3 x + (x |> Option.defaultWith (fun () -> 4))
let limits (x: float) = floor x + ceil x + min x 2.0 + Math.Max(x, 3.0) + Math.Floor x + sin x
let linq (xs: List<int>) = xs.Where(fun x -> x > 1).OrderBy(fun x -> x).First() + xs.Count() + xs.Distinct().Sum()
let anyOrder (xs: List<int>) = xs.Any(fun x -> x > 1) && xs.Any()

// Dates, cultures, comparisons, arguments
let dates (d: DateTime) (span: TimeSpan) = d.AddDays(1.0).Add(span).Subtract(span), d.Subtract(d)
let culture (x: int) = x.ToString("N0", CultureInfo.InvariantCulture) + x.ToString(CultureInfo.CurrentCulture)
let same (a: string) b = a.Equals(b, StringComparison.CurrentCultureIgnoreCase) || String.Equals(a, b, StringComparison.InvariantCulture)
let settings () = Settings(Title = "main", Size = 3)
let count (counter: Counter) =
    counter.Increment(2, silent = true)
    counter.Increment(by = 5)
    counter.Count

let older customer = { customer with Age = customer.Age + 1 }

// Statements
let validate (age: int) name =
    if age < 0 then
        invalidArg (nameof age) "negative"

    if String.length name = 0 then raise (ArgumentException("empty", nameof name))
    if age > 200 then invalidOp "too old"
    age

let record (message: string) =
    journal <- message :: journal
    journal |> List.iter (printfn "%s")
    message.Length |> ignore
    printfn "logged %s" message; journal <- []

let loop limit =
    let mutable i = 0

    while i < limit do
        i <- i + 1
        printfn "%d" i

    for j in 1 .. limit do
        i <- i + j
        i <- i - 1

    try
        i <- i * 2
    finally
        journal <- []
        printfn "done"

    i

// Matches
let area shape =
    match shape with
    | Circle r when r > 0.0 -> Math.PI * r * r
    | Circle _ -> 0.0
    | Square side -> side * side
    | Empty -> 0.0

let kind (value: obj) =
    match value with
    | :? IDisposable
    | :? Version -> "resource"
    | :? string as s when s.Length > 3 -> s
    | null -> "null"
    | _ -> if value :? IComparable then "comparable" else "other"

let axis point =
    match point with
    | (0, _) | (_, 0) -> true
    | (1, _) & (_, 2) -> true
    | _ -> false

let describe =
    function
    | 0 -> "zero"
    | n when n < 0 -> "negative"
    | _ -> "positive"

// Computation expressions
let load (source: Task<int>) =
    task {
        let! value = source.ConfigureAwait(false)
        do! Task.Delay 1
        do! Task.Delay(1).ConfigureAwait(true)

        if value > 1 then
            printfn "%d" value
            journal <- []

        if value > 2 then printfn "more"
        for i in 1..value do printfn "%d" i
        return value + 1
    }

let loadValue (source: ValueTask<string>) (plain: ValueTask) =
    task {
        do! plain.ConfigureAwait(false)
        let! text = source.ConfigureAwait(false)
        return text
    }

let compute (source: Async<int>) =
    async {
        let! value = source

        match value with
        | 0 -> return "none"
        | 1 -> return! async { return "one" }
        | _ ->
            do! Async.Sleep 1
            return string value
    }

let short x = task { return x + 1 }

let numbersTo limit =
    seq {
        yield 0

        for i in 1..limit do
            if i % 2 = 0 then
                yield i
                yield i * 10

        yield! [ 1; 2 ]
    }

let page title items =
    [ yield "<" + title + ">"
      for item in items do
          yield item
      yield "end" ]

let implicitYields flag =
    [ "a"
      if flag then
          "b"
      "c" ]

let evens = query {
    for x in [ 1; 2; 3 ] do
        where (x > 1)
        select (x + 1)
}

// Returned values
let emptyWords (s: string) : string list = s.Split(' ') |> List.ofArray
let words (s: string) = s.Split(' ')
let lookup (key: string) = dict [ key, 1 ]
let readOnly (xs: ResizeArray<int>) : IReadOnlyList<int> = xs
let maybe x = if x > 1 then Some x else None
let table (s: string) = Map.ofList [ s, 1 ]
let copyOf (xs: int seq) = List<int>(xs)
let isLong (s: string) = s.Length > 10
let chosen flag a b = if flag then a else b
let local xs =
    let doubled x = x * 2
    let shout (s: string) = s.ToUpper()
    List.map doubled xs, shout "a"

let hanging xs =
    xs |> List.map (fun x ->
        let y = x + 1
        y * 2)

// One use of every remaining pair, so that both directions are made.
let empties () = String.Empty
let unicode = Regex @"\p{L}[ab1]+"
let angles (x: float) = exp x + log x + cos x + tan x + sinh x + cosh x + tanh x + asin x + acos x + atan x
let angles2 (x: float) =
    Math.Pow(x, 2.0) + Math.Log x + Math.Asin x + Math.Acos x + Math.Atan x + Math.Asinh x + Math.Acosh x + Math.Atanh x
    + Math.MinMagnitude(x, 1.0) + Math.MaxMagnitude(x, 1.0) + Math.BitIncrement x + Math.BitDecrement x
    + Math.ReciprocalEstimate x + Math.ReciprocalSqrtEstimate x + float (MathF.Sinh 1.0f) + Math.Cosh x + Math.Tanh x
let spaces (s: string) = s.TrimEnd().ToLower().ToUpperInvariant().PadRight 4
let powers (x: float) = Math.Log(x, 2.0)
let positions (s: string) = s.LastIndexOf "a" + s.IndexOfAny [| 'a'; 'b' |] + s.LastIndexOfAny([| 'c' |])
let sorted (xs: int list) = List.sort xs, List.sortDescending xs, List.sortByDescending (fun x -> -x) xs
let parts (xs: int seq) =
    xs |> Seq.take 3, xs |> Seq.skipWhile (fun x -> x < 2), xs |> Seq.takeWhile (fun x -> x < 2), Seq.min xs, Seq.maxBy abs xs
let queries (xs: IEnumerable<string>) (ys: IEnumerable<string>) =
    xs.OrderBy(fun x -> x.Length).ThenBy(fun x -> x).ToList(),
    xs.OrderByDescending(fun x -> x.Length).ThenByDescending(fun x -> x).ToArray(),
    xs.SkipLast(1).TakeLast(2).Prepend("a").Append("b").Reverse(),
    xs.UnionBy(ys, (fun x -> x.Length)),
    xs.IntersectBy([ 1 ], (fun x -> x.Length)),
    xs.UnionBy(ys, (fun x -> x)).IntersectBy(ys, (fun x -> x)),
    xs.Order().Concat(ys).Except(ys).Union(ys).Intersect(ys).Single()

/// Runs posted work on one thread, as a UI does.
type SingleThread() =
    inherit SynchronizationContext()
    let work = new BlockingCollection<unit -> unit>()
    override _.Post(callback, state) = work.Add(fun () -> callback.Invoke state)

    member this.Run(start: unit -> Task<'T>) =
        SynchronizationContext.SetSynchronizationContext this
        let task = start ()
        task.ContinueWith(fun (_: Task<'T>) -> work.CompleteAdding()) |> ignore

        for action in work.GetConsumingEnumerable() do
            action ()

        task

let threadAfterAwait () =
    let context = SingleThread()
    let before = Environment.CurrentManagedThreadId

    let after =
        context.Run(fun () ->
            task {
                do! Task.Delay(1).ConfigureAwait(true)
                return Environment.CurrentManagedThreadId
            })

    if after.Result = before then "same thread" else "another thread"

let threadAfterFreeAwait () =
    let context = SingleThread()
    let before = Environment.CurrentManagedThreadId

    let after =
        context.Run(fun () ->
            task {
                do! Task.Delay(1).ConfigureAwait(false)
                return Environment.CurrentManagedThreadId
            })

    if after.Result = before then "same thread" else "another thread"

// Several tasks at once
let allResults () =
    task {
        let! results = Task.WhenAll(Task.FromResult 1, Task.FromResult 2)
        return String.Join(",", results)
    }

let allPiped () =
    task {
        let! results =
            [ 3; 4 ]
            |> Seq.map (fun n -> Task.FromResult n)
            |> Task.WhenAll

        return String.Join(",", results)
    }

let allFail () =
    task {
        do! Task.WhenAll([ Task.CompletedTask; Task.FromException(FormatException()) ])
        return "no failure"
    }

let anyResult () =
    task {
        let! first = Task.WhenAny [| Task.FromResult 5; Task.FromResult 6 |]
        return first.Result
    }

let anyPlain () =
    task {
        let! first = Task.WhenAny(Task.CompletedTask, Task.FromException(FormatException()))
        return string first.IsCompleted
    }

let eachItem () =
    let seen = ConcurrentBag<int>()

    Parallel.ForEach(
        [ 1; 2; 3 ],
        fun item ->
            seen.Add item
            seen.Add(item + 1)
    )
    |> ignore

    seen.Count

let mostAtOnce () =
    let running = ref 0
    let most = ref 0

    Parallel
        .ForEachAsync([ 1; 2 ], ParallelOptions(MaxDegreeOfParallelism = 2), fun _ token ->
            ValueTask(
                task {
                    let now = Interlocked.Increment running
                    lock most (fun () -> most.Value <- max most.Value now)
                    do! Task.Delay(100, token)
                    Interlocked.Decrement running |> ignore
                }
                :> Task
            ))
        .Wait()

    most.Value

let stream () =
    { new IAsyncEnumerable<int> with
        member _.GetAsyncEnumerator _ =
            let next = ref 0

            { new IAsyncEnumerator<int> with
                member _.Current = next.Value

                member _.MoveNextAsync() =
                    next.Value <- next.Value + 1
                    ValueTask<bool>(next.Value <= 4)

                member _.DisposeAsync() = ValueTask() } }

let eachOfStream () =
    let seen = ConcurrentBag<int>()

    task {
        do!
            Parallel.ForEachAsync(stream (), fun item _ ->
                seen.Add item
                ValueTask())

        return seen.Count
    }

let eachFails () =
    task {
        do! Parallel.ForEachAsync([ 1 ], CancellationToken.None, fun _ _ -> raise (FormatException()))
        return "no failure"
    }

module Streams =
    open System.Reactive.Concurrency
    open System.Reactive.Disposables
    open System.Reactive.Disposables.Fluent
    open System.Reactive.Linq
    open System.Reactive.Subjects

    let soon = TimeSpan.FromMilliseconds 1.0

    /// System.Reactive's methods.
    let combined (a: IObservable<int>) (b: IObservable<int>) (inner: IObservable<IObservable<int>>) =
        let pairs = a.CombineLatest(b, (fun x y -> x + y)).Merge(a.Zip(b, (fun x y -> x * y)))
        let latest = a.WithLatestFrom(b, (fun x y -> x - y)).Concat(a.Amb(b))
        pairs.Merge(latest).Merge(inner.Switch()).Merge(inner.Merge()).Merge(a.SelectMany(fun x -> b))

    let chosen (a: IObservable<int>) (b: IObservable<int>) =
        let some = a.Take(3).Skip(1).TakeWhile(fun x -> x < 9).SkipWhile(fun x -> x < 0)
        let ends = a.TakeUntil(b).SkipUntil(b).TakeLast(2).SkipLast(1)
        let one = a.FirstAsync().Concat(a.LastAsync()).Concat(a.Min()).Concat(a.Max())
        let checks = a.Any(fun x -> x > 1).Concat(a.All(fun x -> x > 1))
        let totals = a.Scan(fun x y -> x + y).Concat(a.Aggregate(fun x y -> x + y))
        struct (some, ends, one, checks, totals)

    let plain (a: IObservable<int>) (log: int -> unit) =
        a
            .Where(fun x -> x > 0)
            .DistinctUntilChanged()
            .Throttle(soon)
            .Sample(soon)
            .Delay(soon)
            .StartWith(1)
            .Append(2)
            .DefaultIfEmpty(3)
            .Catch(a)
            .Retry(2)
            .Repeat(2)
            .Timeout(soon)
            .Do(log)
            .Finally(fun () -> log 0)
            .ObserveOn(Scheduler.Default)
            .Publish()
            .RefCount()

    let listen (a: IObservable<int>) (seen: ResizeArray<string>) (all: CompositeDisposable) =
        a.Replay(1).Connect() |> ignore
        a.Subscribe((fun x -> seen.Add(string x)), (fun (e: exn) -> seen.Add e.Message), (fun () -> seen.Add "end")).DisposeWith(all) |> ignore

    let fail (subject: Subject<int>) = subject.OnError(exn "broken")

    /// The functions of FSharp.Control.Reactive.
    let piped (a: IObservable<int>) (b: IObservable<int>) (seen: ResizeArray<string>) =
        a
        |> FSharp.Control.Reactive.Observable.filter (fun x -> x > 1)
        |> FSharp.Control.Reactive.Observable.distinctUntilChanged
        |> FSharp.Control.Reactive.Observable.take 3
        |> FSharp.Control.Reactive.Observable.merge b
        |> FSharp.Control.Reactive.Observable.subscribeWithError (fun x -> seen.Add(string x)) (fun e -> seen.Add e.Message)

    let show (run: Subject<int> -> Subject<int> -> ResizeArray<string> -> unit) =
        use a = new Subject<int>()
        use b = new Subject<int>()
        let seen = ResizeArray()
        run a b seen
        String.Join(",", seen)

let outcome (run: unit -> string) =
    try
        run ()
    with error ->
        error.GetBaseException().GetType().Name

[<EntryPoint>]
let main _ =
    let show name (run: unit -> string) = Console.Out.WriteLine(name + ": " + outcome run)
    show "longCondition" (fun () -> longCondition 1 1)
    show "ordered" (fun () -> String.Join(",", ordered [ { Name = "Bo"; Age = 3; Active = true }; { Name = "Al"; Age = 2; Active = true } ]))
    show "validate" (fun () -> string (validate -1 "a"))
    show "area" (fun () -> string (area (Square 2.0)))
    show "loop" (fun () -> string (loop 2))
    show "numbersTo" (fun () -> String.Join(",", numbersTo 2))
    show "page" (fun () -> String.Join(",", page "t" [ "x" ]))
    show "compute" (fun () -> compute (async { return 1 }) |> Async.RunSynchronously)
    show "load" (fun () -> string (load(Task.Delay(1).ContinueWith(fun (_: Task) -> 1)).Result))
    show "loadValue" (fun () -> (loadValue (ValueTask<string> "v") ValueTask.CompletedTask).Result)
    show "allResults" (fun () -> allResults().Result)
    show "allPiped" (fun () -> allPiped().Result)
    show "allFail" (fun () -> allFail().GetAwaiter().GetResult())
    show "anyResult" (fun () -> string (anyResult().Result))
    show "anyPlain" (fun () -> anyPlain().GetAwaiter().GetResult())
    show "eachItem" (fun () -> string (eachItem ()))
    show "mostAtOnce" (fun () -> string (mostAtOnce ()))
    show "eachOfStream" (fun () -> string (eachOfStream().Result))
    show "eachFails" (fun () -> eachFails().GetAwaiter().GetResult())
    show "threadAfterAwait" threadAfterAwait
    show "threadAfterFreeAwait" threadAfterFreeAwait
    show "older" (fun () -> string (older { Name = "Bo"; Age = 3; Active = true }).Age)
    show "culture" (fun () -> culture 1234)
    show "elmish" Stores.elmish
    show "fluxor" Stores.fluxor

    show "listen" (fun () ->
        Streams.show (fun a _ seen ->
            let all = new System.Reactive.Disposables.CompositeDisposable()
            Streams.listen a seen all
            a.OnNext 1
            all.Dispose()
            a.OnNext 2))

    show "fail" (fun () ->
        Streams.show (fun a _ seen ->
            Streams.listen a seen (new System.Reactive.Disposables.CompositeDisposable())
            Streams.fail a))

    show "piped" (fun () ->
        Streams.show (fun a b seen ->
            use _ = Streams.piped a b seen
            List.iter a.OnNext [ 1; 2; 2; 3 ]
            b.OnNext 0))
    0
