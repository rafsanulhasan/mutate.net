using System.Diagnostics;
using MutateNet.Core;

namespace MutateNet.FSharp.Tests;

/// <summary>
/// Every/EveryMutator.fs has something for every F# mutator to change. All of it must compile, and the program must
/// behave as the change says when one of its mutants is active.
/// </summary>
public sealed class EveryMutatorTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "mutate-fsharp-tests", Guid.NewGuid().ToString("n"));

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task Every_mutator_finds_something_compiles_and_changes_the_program()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(_root);
        string source = Path.Combine(AppContext.BaseDirectory, "Every");
        foreach (string file in Directory.EnumerateFiles(source))
        {
            File.Copy(file, Path.Combine(_root, Path.GetFileName(file)));
        }

        var module = new FSharpLanguageModule();
        MutationFilter filter = MutationFilter.All with { Profile = MutatorProfile.All };
        MutationBuildResult result = await module.BuildAsync(new MutationBuildRequest(Path.Combine(_root, "Every.fsproj"), Path.Combine(_root, "out"), filter), cancellationToken);

        Assert.Empty(result.Errors);
        Assert.Empty(result.Warnings);
        Assert.Empty(result.Mutants.Where(m => m.Status == MutantStatus.CompileError).Select(m => $"{m.Location.StartLine} {m.MutatorId}: {m.OriginalText} -> {m.ReplacementText}: {m.StatusReason}"));
        Assert.Empty(module.Mutators.Select(m => m.Id).Except(result.Mutants.Select(m => m.MutatorId)));

        string program = Path.Combine(_root, "bin", "Debug", "net10.0", "Every.dll");
        string original = await RunAsync(program, 0, cancellationToken);
        File.Copy(result.ArtifactPath!, program, overwrite: true);
        Assert.Equal(original, await RunAsync(program, 0, cancellationToken));

        (string MutatorId, string Original, string Expected)[] cases =
        [
            ("conditional.to-false", "a > 0\n        && b > 0", "longCondition: not both"),
            ("linq.orderby-to-orderbydescending", "List.sortBy", "ordered: B.3,A.2"),
            ("statement.remove-throw", "invalidArg (nameof age) \"negative\"", "validate: -1"),
            ("exception.to-base", "invalidArg (nameof age) \"negative\"", "validate: Exception"),
            ("switch.remove-arm", "Square side -> side * side", "area: MatchFailureException"),
            ("statement.remove-expression", "i <- i * 2", "loop: 3"),
            ("statement.remove-yield-return", "yield i * 10", "numbersTo: 0,2,1,2"),
            ("statement.remove-yield-return", "yield item", "page: <t>,end"),
            ("switch.remove-arm", "1 -> return! async { return \"one\" }", "compute: 1"),
            ("async.configure-await-capture", "Task.Delay(1).ConfigureAwait(false)", "threadAfterFreeAwait: same thread"),
            ("async.configure-await-release", "Task.Delay(1).ConfigureAwait(true)", "threadAfterAwait: another thread"),
            ("async.whenall-to-whenany", "Task.WhenAll(Task.FromResult 1, Task.FromResult 2)", "allResults: 1,0"),
            ("async.whenall-to-whenany", "Task.WhenAll([ Task.CompletedTask; Task.FromException(FormatException()) ])", "allFail: no failure"),
            ("async.whenany-to-whenall", "Task.WhenAny [| Task.FromResult 5; Task.FromResult 6 |]", "anyResult: 6"),
            ("async.whenany-to-whenall", "Task.WhenAny(Task.CompletedTask, Task.FromException(FormatException()))", "anyPlain: FormatException"),
            ("parallel.ignore-failures", "Parallel.ForEachAsync([ 1 ], CancellationToken.None, fun _ _ -> raise (FormatException()))", "eachFails: no failure"),
            ("with.remove", "{ customer with Age = customer.Age + 1 }", "older: 3"),
            ("rx.leak-subscription", "a.Subscribe((fun x -> seen.Add(string x)), (fun (e: exn) -> seen.Add e.Message), (fun () -> seen.Add \"end\")).DisposeWith(all)", "listen: 1,2"),
            ("rx.error-to-completed", "subject.OnError(exn \"broken\")", "fail: end"),
            ("rx.remove-distinct", "FSharp.Control.Reactive.Observable.distinctUntilChanged", "piped: 2,2,3,0"),
            ("store.reducer.ignore-action", "{ model with\n            Count = 0\n            Step = step }", "elmish: 7 1 1"),
            ("store.reducer.drop-update", "step", "elmish: 0 1 1"),
            ("store.effect.drop-command", "Cmd.ofMsg Increment", "elmish: 0 5 0"),
            ("store.reducer.ignore-action", "{ state with Text = text; Count = text.Length }", "fluxor:  7 3 False"),
            ("store.reducer.drop-update", "text.Length", "fluxor: abc 7 3 False"),
            ("store.effect.ignore-action", "task { dispatcher.Dispatch(text) } :> Task", "fluxor: abc 3 2 False"),
            ("store.dispatch.twice", "dispatcher.Dispatch(1)", "fluxor: abc 3 4 False"),
            ("store.middleware.allow-action", "action :? string", "fluxor: abc 3 3 True"),
        ];
        (string MutatorId, string Start, string Expected)[] multiLine =
        [
            ("async.whenall-to-whenany", "[ 3; 4 ]\n", "allPiped: 3,0"),
            ("parallel.first-item-only", "Parallel.ForEach(\n", "eachItem: 2"),
            ("parallel.one-at-a-time", "Parallel\n", "mostAtOnce: 1"),
            ("parallel.first-item-only", "Parallel.ForEachAsync(stream ()", "eachOfStream: 1"),
        ];
        cases = [.. cases, .. multiLine.Select(c => (c.MutatorId,
            result.Mutants.First(m => m.MutatorId == c.MutatorId && m.OriginalText.ReplaceLineEndings("\n").StartsWith(c.Start, StringComparison.Ordinal)).OriginalText.ReplaceLineEndings("\n"),
            c.Expected))];
        await Parallel.ForEachAsync(cases, cancellationToken, async (c, token) =>
        {
            Assert.DoesNotContain(c.Expected + "\n", original, StringComparison.Ordinal);
            // The same line can be there twice (Task.Delay(1) in load, which has no context to leave): the last one is meant for it.
            Mutant mutant = c.MutatorId == "async.configure-await-release"
                ? result.Mutants.Last(m => m.MutatorId == c.MutatorId && m.OriginalText.ReplaceLineEndings("\n") == c.Original)
                : result.Mutants.First(m => m.MutatorId == c.MutatorId && m.OriginalText.ReplaceLineEndings("\n") == c.Original);
            Assert.Contains(c.Expected + "\n", await RunAsync(program, mutant.Id, token), StringComparison.Ordinal);
        });
    }

    private static async Task<string> RunAsync(string program, int mutant, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo("dotnet", [program]) { RedirectStandardOutput = true };
        // When these tests are themselves run by mutate.net, its control page is not for this program: it would win over the variable.
        start.Environment.Remove("MUTATE_CONTROL_FILE");
        start.Environment["MUTATE_ACTIVE_MUTANT"] = mutant.ToString(System.Globalization.CultureInfo.InvariantCulture);
        using Process process = Process.Start(start)!;
        string output = await process.StandardOutput.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        return output.ReplaceLineEndings("\n");
    }
}
