namespace MutateNet.FSharp.Tests;

/// <summary>Mutants that keep a value of the whole process from being filled on first use are flagged, so the runner gives them a fresh host.</summary>
public sealed class LazyStateTests
{
    private const string Module = """
        module Sample
        let load () = "x"
        let gate = obj ()
        let mutable table : string = null
        let mutable cached : string option = None
        let mutable ready = false
        let cell : string option ref = ref None
        module Store =
            let mutable table : string = null
        """;

    private const string Collections = """
        module Sample
        open System.Collections.Generic
        open System.Collections.Concurrent
        let load () = "x"
        let cache = Dictionary<int, string>()
        let concurrent = ConcurrentDictionary<int, string>()
        let seen = HashSet<int>()
        let mutable known : Map<int, string> = Map.empty
        """;

    [Theory]
    // The condition, and the code around it.
    [InlineData("if isNull table then table <- load ()", "isNull table", true)]
    [InlineData("if Store.table = null then Store.table <- load ()", "Store.table = null", true)]
    [InlineData("if table = null || a > 3 then table <- load ()", "a > 3", true)]
    [InlineData("if not ready then\n        load () |> ignore\n        ready <- true", "not ready", true)]
    [InlineData("if a > 1 then\n        if isNull table then table <- load ()\n        a |> ignore", "if isNull table then table <- load ()\n        a |> ignore", true)]
    [InlineData("lock gate (fun () -> if isNull table then table <- load ())", "lock gate (fun () -> if isNull table then table <- load ())", true)]
    [InlineData("if cell.Value.IsNone then cell.Value <- Some (load ())", "cell.Value.IsNone", true)]
    [InlineData("if Option.isNone cell.Value then cell := Some (load ())", "Option.isNone cell.Value", true)]
    [InlineData("match cached with\n    | Some _ -> ()\n    | None when a > 3 -> cached <- Some (load ())\n    | None -> ()", "a > 3", true)]
    [InlineData("match cached with\n    | Some _ -> ()\n    | None -> cached <- Some (load ())", "Some _ -> ()", true)]
    [InlineData("cached |> Option.defaultWith (fun () ->\n        cached <- Some (load ())\n        \"y\") |> ignore", "cached |> Option.defaultWith (fun () ->\n        cached <- Some (load ())\n        \"y\") |> ignore", true)]
    // Members of other assemblies in the condition.
    [InlineData("if isNull table || System.Char.IsDigit 'x' || a > 3 then table <- load ()", "a > 3", true)]
    // The code that fills the value: the coverage pass sees that it runs once.
    [InlineData("if isNull table then table <- load ()", "table <- load ()", false)]
    // Nothing is filled, or not on first use.
    [InlineData("if isNull table then a |> ignore", "a |> ignore", false)]
    [InlineData("if a > 1 then table <- load ()", "a > 1", false)]
    [InlineData("if a > 1 then\n        if isNull table then table <- load ()", "a > 1", false)]
    [InlineData("if isNull table then ready <- (a > 3)", "a > 3", false)]
    [InlineData("if isNull table then table <- load ()\n    printfn \"%d\" (a + 1)", "a + 1", false)]
    [InlineData("let mutable own : string = null\n    if a > 1 || isNull own then own <- load ()", "a > 1", false)]
    // A function that is only passed on.
    [InlineData("List.iter (fun x -> if x > a && isNull table then table <- load ()) [ 1 ]", "List.iter (fun x -> if x > a && isNull table then table <- load ()) [ 1 ]", false)]
    public void A_mutant_that_keeps_a_module_value_from_being_filled_needs_a_fresh_host(string body, string original, bool fresh) =>
        Check($"{Module}\nlet run (a: int) =\n    {body}\n    a\n", original, fresh);

    [Theory]
    [InlineData("static let mutable table : string = null", "if isNull table || a > 3 then table <- \"x\"", true)]
    [InlineData("let mutable table : string = null", "if isNull table || a > 3 then table <- \"x\"", false)]
    [InlineData("static member val Table : string = null with get, set", "if isNull Cache.Table || a > 3 then Cache.Table <- \"x\"", true)]
    [InlineData("member val Table : string = null with get, set", "if isNull this.Table || a > 3 then this.Table <- \"x\"", false)]
    public void So_does_one_of_a_static_value_of_a_type(string state, string body, bool fresh) =>
        Check($"module Sample\ntype Cache() =\n    {state}\n    member this.Run(a: int) =\n        {body}\n        a\n", "a > 3", fresh);

    [Theory]
    // Ask, then add.
    [InlineData("match cache.TryGetValue a with\n    | true, v when b > 3 -> v\n    | _ ->\n        let v = load ()\n        cache[a] <- v\n        v", "b > 3", true)]
    [InlineData("match cache.TryGetValue a with\n    | true, v -> v\n    | _ ->\n        let v = load ()\n        cache.Add(a, v)\n        v", "true, v -> v", true)]
    [InlineData("if cache.ContainsKey a || b > 3 then cache[a]\n    else\n        cache.[a] <- load ()\n        cache[a]", "b > 3", true)]
    [InlineData("if not (seen.Contains a) || b > 3 then seen.Add a |> ignore\n    \"\"", "b > 3", true)]
    [InlineData("if seen.Add a || b > 3 then load () |> ignore\n    \"\"", "b > 3", true)]
    [InlineData("match Map.tryFind a known with\n    | Some v when b > 3 -> v\n    | _ ->\n        known <- Map.add a (load ()) known\n        \"\"", "b > 3", true)]
    // Asked before, kept in a variable.
    [InlineData("let found, v = cache.TryGetValue a\n    if found && b > 3 then v\n    else\n        cache[a] <- load ()\n        cache[a]", "b > 3", true)]
    [InlineData("let (found: bool), v = cache.TryGetValue a\n    if found && b > 3 then v\n    else\n        cache[a] <- load ()\n        cache[a]", "b > 3", true)]
    // Set as a property, and a function in the condition.
    [InlineData("if not (cache.ContainsKey a) || b > 3 then cache.Item(a) <- load ()\n    \"\"", "b > 3", true)]
    [InlineData("if [ 1 ] |> List.exists (fun x -> b > 3 && cache.ContainsKey x) |> not then cache[a] <- load ()\n    \"\"", "b > 3", true)]
    // One call that does both.
    [InlineData("concurrent.GetOrAdd(a + 5, fun _ -> load ())", "a + 5", true)]
    [InlineData("concurrent.GetOrAdd(a, fun _ -> load ()) |> ignore\n    \"\"", "concurrent.GetOrAdd(a, fun _ -> load ()) |> ignore", true)]
    // The code that adds the entry: the coverage pass sees that it runs once.
    [InlineData("concurrent.GetOrAdd(a, fun _ -> string (b + 5))", "b + 5", false)]
    [InlineData("if not (cache.ContainsKey a) then cache[a] <- string (b + 5)\n    \"\"", "b + 5", false)]
    // Not shared, another collection, or nothing added.
    [InlineData("let own = Dictionary<int, string>()\n    if not (own.ContainsKey a) || b > 3 then own[a] <- load ()\n    \"\"", "b > 3", false)]
    [InlineData("if seen.Contains a || b > 3 then cache[a] <- load ()\n    \"\"", "b > 3", false)]
    [InlineData("match cache.TryGetValue a with\n    | true, v when b > 3 -> v\n    | _ -> load ()", "b > 3", false)]
    [InlineData("if b > 3 then cache[a] <- load ()\n    \"\"", "b > 3", false)]
    public void So_does_one_that_keeps_an_entry_from_being_added(string body, string original, bool fresh) =>
        Check($"{Collections}\nlet run (a: int) (b: int) : string =\n    {body}\n", original, fresh);

    [Theory]
    [InlineData("let cache = Dictionary<int, string>()\n    fun (n: int) ->\n        if not (cache.ContainsKey n) || n > 3 then cache[n] <- load n\n        cache[n]", true)]
    [InlineData("let cache = Dictionary<int, string>()\n    (fun (n: int) ->\n        if not (cache.ContainsKey n) || n > 3 then cache[n] <- load n\n        cache[n])", true)]
    [InlineData("fun (n: int) ->\n        let cache = Dictionary<int, string>()\n        if not (cache.ContainsKey n) || n > 3 then cache[n] <- load n\n        cache[n]", false)]
    public void So_does_one_in_a_function_that_keeps_its_results(string body, bool fresh) =>
        Check($"module Sample\nopen System.Collections.Generic\nlet memoize (load: int -> string) =\n    {body}\n", "n > 3", fresh);

    [Fact]
    public void So_does_one_of_a_collection_of_a_type() =>
        Check("module Sample\nopen System.Collections.Generic\ntype Cache() =\n    static let cache = Dictionary<int, string>()\n    member _.Get(a: int) =\n        if not (cache.ContainsKey a) || a > 3 then cache[a] <- \"x\"\n        cache[a]\n", "a > 3", fresh: true);

    [Fact]
    public void Without_types_nothing_is_flagged() =>
        Assert.All(FSharpCode.Find($"{Module}\nlet run () = if isNull table then table <- load ()\n"), c => Assert.False(c.NeedsFreshHost));

    private static void Check(string source, string original, bool fresh)
    {
        source = source.ReplaceLineEndings("\n");
        FSharpCandidate[] found = [.. FSharpCode.Find(source, _ => true, typed: true).Where(c =>
        {
            (int start, int end) = c.Shown ?? (c.Start, c.End);
            return source[start..end] == original.ReplaceLineEndings("\n");
        })];

        Assert.NotEmpty(found);
        Assert.All(found, c => Assert.Equal(fresh, c.NeedsFreshHost));
    }
}
