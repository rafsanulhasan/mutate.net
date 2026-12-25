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

        (await worker.ReadAsync(Token)).ShouldBe("ready @@mutate ü");
        (await worker.SendAsync("run é", Token)).ShouldBeTrue();
        (await worker.ReadAsync(Token)).ShouldBe("passed");
        await worker.StopAsync();

        Assert.Multiple(
            () => worker.Log.ShouldContain("starting", Case.Sensitive),
            () => worker.Log.ShouldContain("noise", Case.Sensitive),
            () => worker.Log.ShouldContain("a warning", Case.Sensitive),
            () => worker.Log.ShouldNotContain("passed", Case.Sensitive),
            () => program.Inputs.ShouldBe(["run é"]));
        FakeCall call = program.Starts.ShouldHaveSingleItem();
        Assert.Multiple(
            () => call.Arguments.ShouldBe(["--serve", "x"]),
            () => Path.GetFullPath(call.Directory).TrimEnd('/', '\\').ShouldBe(Path.GetFullPath(Path.GetTempPath()).TrimEnd('/', '\\')),
            () => call.Variables["MUTATE_ä"].ShouldBe("ö"),
            () => call.Variables.ContainsKey("HOME").ShouldBeFalse());
        (await FakeCommand.EndsAsync(call.ProcessId)).ShouldBeTrue();
    }

    [Fact]
    public async Task One_that_ended_gives_no_answer_and_takes_no_request()
    {
        using var program = new FakeCommand(new FakeAnswer { Output = "bye\n" });
        TestWorker worker = Start(program);

        (await worker.ReadAsync(Token)).ShouldBeNull();
        (await FakeCommand.EndsAsync(program.Starts.ShouldHaveSingleItem().ProcessId)).ShouldBeTrue();
        bool sent = true;
        for (int i = 0; i < 100 && sent; i++)
        {
            sent = await worker.SendAsync(new string('x', 70_000), Token);
        }

        sent.ShouldBeFalse();
        await worker.StopAsync();
        worker.Log.Trim().ShouldBe("bye");
    }

    [Fact]
    public async Task Stopping_it_stops_what_it_started()
    {
        using var program = new FakeCommand(new FakeAnswer { StartsChild = true, Output = "@@mutate up\n", Replies = [new FakeReply()] });
        TestWorker worker = Start(program);
        await worker.ReadAsync(Token);
        int child = program.Starts.ShouldHaveSingleItem().ChildId!.Value;

        await worker.StopAsync();

        (await FakeCommand.EndsAsync(child)).ShouldBeTrue();
    }

    [Fact]
    public void A_program_that_does_not_start_is_named()
    {
        TreeRunFailedException error = Should.Throw<TreeRunFailedException>(() => TestWorker.Start("no-such-program", [], Path.GetTempPath(), new Dictionary<string, string?>()));

        Assert.Multiple(
            () => error.Message.ShouldStartWith("Could not start no-such-program: ", Case.Sensitive),
            () => Should.Throw<ArgumentNullException>(() => TestWorker.Start("x", [], "", null!)).ParamName.ShouldBe("environment"));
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
        (await caller.CheckAsync(() => worker.ReadAsync(Token))).ShouldBe("yes");
        await caller.CheckAsync(worker.StopAsync);
    }

    [Fact]
    public async Task Stopping_it_waits_until_it_is_gone()
    {
        using var program = new FakeCommand(new FakeAnswer { Replies = [new FakeReply { ClosesError = true, Output = "@@mutate closed\n" }] });
        TestWorker worker = Start(program);
        await worker.SendAsync("go", Token);
        await worker.ReadAsync(Token);
        int id = program.Starts.ShouldHaveSingleItem().ProcessId;

        await worker.StopAsync();

        Should.Throw<ArgumentException>(() => System.Diagnostics.Process.GetProcessById(id));
    }

    [Fact]
    public async Task A_long_request_leaves_the_callers_context_alone()
    {
        using var program = new FakeCommand(new FakeAnswer { DelayMilliseconds = 300, Replies = [new FakeReply()] });
        TestWorker worker = Start(program);

        // More than fits in the pipe, so sending has to wait for the program.
        (await new CallersContext().CheckAsync(() => worker.SendAsync(new string('x', 1_000_000), Token))).ShouldBeTrue();

        await worker.StopAsync();
    }
}
