using MutateNet.Core;
using MutateNet.Testing;

namespace MutateNet.Tree.Tests;

/// <summary>The process that runs tests and answers one line per request.</summary>
public sealed class TestWorkerTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static TestWorker Start(FakeCommand program, params string[] arguments) =>
        TestWorker.Start(program.FilePath, arguments, Path.GetTempPath(), new Dictionary<string, string?> { ["MUTATE_ä"] = "ö", ["HOME"] = null });

    [Fact]
    public async Task It_answers_requests_behind_its_mark_and_the_rest_is_its_log()
    {
        using var program = new FakeCommand(new FakeAnswer
        {
            Output = "starting\nhalf a line@@mutate ready @@mutate ü\n",
            Error = "a warning\n",
            Replies = [new FakeReply { WhenInput = "run é", Output = "noise\n@@mutate passed\n" }, new FakeReply { Output = "@@mutate what?\n" }],
        });
        TestWorker worker = Start(program, "--serve", "x");

        Assert.Equal("ready @@mutate ü", await worker.ReadAsync(Token));
        Assert.True(await worker.SendAsync("run é", Token));
        Assert.Equal("passed", await worker.ReadAsync(Token));
        await worker.StopAsync();

        Assert.Contains("starting", worker.Log, StringComparison.Ordinal);
        Assert.Contains("noise", worker.Log, StringComparison.Ordinal);
        Assert.Contains("a warning", worker.Log, StringComparison.Ordinal);
        Assert.DoesNotContain("passed", worker.Log, StringComparison.Ordinal);
        Assert.Equal(["run é"], program.Inputs);
        FakeCall call = Assert.Single(program.Starts);
        Assert.Equal(["--serve", "x"], call.Arguments);
        Assert.Equal(Path.GetFullPath(Path.GetTempPath()).TrimEnd('/', '\\'), Path.GetFullPath(call.Directory).TrimEnd('/', '\\'));
        Assert.Equal("ö", call.Variables["MUTATE_ä"]);
        Assert.False(call.Variables.ContainsKey("HOME"));
        Assert.True(await FakeCommand.EndsAsync(call.ProcessId));
    }

    [Fact]
    public async Task One_that_ended_gives_no_answer_and_takes_no_request()
    {
        using var program = new FakeCommand(new FakeAnswer { Output = "bye\n" });
        TestWorker worker = Start(program);

        Assert.Null(await worker.ReadAsync(Token));
        Assert.True(await FakeCommand.EndsAsync(Assert.Single(program.Starts).ProcessId));
        bool sent = true;
        for (int i = 0; i < 100 && sent; i++)
        {
            sent = await worker.SendAsync(new string('x', 70_000), Token);
        }

        Assert.False(sent);
        await worker.StopAsync();
        Assert.Equal("bye", worker.Log.Trim());
    }

    [Fact]
    public async Task Stopping_it_stops_what_it_started()
    {
        using var program = new FakeCommand(new FakeAnswer { StartsChild = true, Output = "@@mutate up\n", Replies = [new FakeReply()] });
        TestWorker worker = Start(program);
        await worker.ReadAsync(Token);
        int child = Assert.Single(program.Starts).ChildId!.Value;

        await worker.StopAsync();

        Assert.True(await FakeCommand.EndsAsync(child));
    }

    [Fact]
    public void A_program_that_does_not_start_is_named()
    {
        TreeRunFailedException error = Assert.Throws<TreeRunFailedException>(() => TestWorker.Start("no-such-program", [], Path.GetTempPath(), new Dictionary<string, string?>()));

        Assert.StartsWith("Could not start no-such-program: ", error.Message, StringComparison.Ordinal);
        Assert.Throws<ArgumentNullException>("environment", () => TestWorker.Start("x", [], "", null!));
    }

    [Fact]
    public async Task The_callers_context_is_left_alone()
    {
        using var program = new FakeCommand(new FakeAnswer { Replies = [new FakeReply { Output = "@@mutate yes\n", DelayMilliseconds = 50 }] });
        var caller = new CallersContext();
        TestWorker? worker = null;
        await caller.CheckAsync(() =>
        {
            worker = Start(program);
            return Task.CompletedTask;
        });

        await worker!.SendAsync("go", Token);
        Assert.Equal("yes", await caller.CheckAsync(() => worker.ReadAsync(Token)));
        await caller.CheckAsync(worker.StopAsync);
    }
}
