using System.Diagnostics;
using MutateNet.Core;
using MutateNet.Go;
using MutateNet.Testing;

namespace MutateNet.Cli.Tests;

/// <summary>What the stored verdicts of a project depend on, in languages where all tests share one hash.</summary>
public sealed class VerdictInputsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-inputs-").FullName;

    public VerdictInputsTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, ".git"));
        Directory.CreateDirectory(Path.Combine(_root, "shop"));
        File.WriteAllText(Path.Combine(_root, "shop", "go.mod"), "module shop\n");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Shop => Path.Combine(_root, "shop");

    private async Task<string?> HashAsync(FakeAnswer answer, params string[] options)
    {
        using var go = new FakeCommand(answer);
        return await new VerdictInputs(Shop, []).OfProjectAsync(new GoLanguageModule(new GoEngine("core", go.FilePath)), options, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Files_tools_and_options_count()
    {
        var old = new FakeAnswer { Output = "go1.27.5" };
        string? before = await HashAsync(old, "a"), same = await HashAsync(old, "a"), option = await HashAsync(old, "b"), tool = await HashAsync(new FakeAnswer { Output = "go1.28.0" }, "a");
        File.WriteAllText(Path.Combine(Shop, "sums_test.go"), "package shop\n");
        string? file = await HashAsync(old, "a");

        Assert.Multiple(
            () => before.ShouldNotBeNull(),
            () => same.ShouldBe(before),
            () => new[] { before, option, tool, file }.Distinct().Count().ShouldBe(4));
    }

    [Fact]
    public async Task Without_an_answer_from_a_tool_nothing_is_known()
    {
        string? failed = await HashAsync(new FakeAnswer { ExitCode = 1 });
        string? missing = await new VerdictInputs(Shop, []).OfProjectAsync(new GoLanguageModule(new GoEngine("core", Path.Combine(_root, "no-go"))), [], TestContext.Current.CancellationToken);
        string? unknown = await new VerdictInputs(Shop, []).OfProjectAsync(Substitute.For<ILanguageModule>(), [], TestContext.Current.CancellationToken);

        Assert.Multiple(
            () => failed.ShouldBeNull(),
            () => missing.ShouldBeNull(),
            () => unknown.ShouldBeNull());
    }

    [Fact]
    public async Task No_file_is_still_being_read_when_a_tool_does_not_start()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A named pipe makes the reading wait, and Windows has none in a folder.");
        string pipe = Path.Combine(Shop, "slow.go");
        using (Process make = Process.Start("mkfifo", [pipe]))
        {
            await make.WaitForExitAsync(TestContext.Current.CancellationToken);
        }

        Task<string?> hash = new VerdictInputs(Shop, []).OfProjectAsync(new GoLanguageModule(new GoEngine("core", Path.Combine(_root, "no-go"))), [], TestContext.Current.CancellationToken);
        Task first = await Task.WhenAny(hash, Task.Delay(500, TestContext.Current.CancellationToken));
        // Opening the pipe to write lets the reading go on.
        await File.WriteAllTextAsync(pipe, "package shop\n", TestContext.Current.CancellationToken);
        string? answer = await hash;

        Assert.Multiple(
            () => first.ShouldNotBe(hash),
            () => answer.ShouldBeNull());
    }

    [Fact]
    public void A_run_leaves_out_its_own_files()
    {
        File.WriteAllText(Path.Combine(Shop, "mutate.json"), "{}");
        File.WriteAllText(Path.Combine(Shop, "mutate.toon"), "");
        File.WriteAllText(Path.Combine(Shop, "mutate.go"), "");

        VerdictInputs.OwnFiles("out", "verdicts.json", Shop, [null, "more.json"])
            .ShouldBe(["out", Path.Combine(Shop, "mutate.json"), Path.Combine(Shop, "mutate.toon"), "more.json", "verdicts.json"], ignoreOrder: true);
        VerdictInputs.OwnFiles("out", null, Path.Combine(_root, "none"), []).ShouldBe(["out"]);
    }

    [Fact]
    public void The_repository_is_the_nearest_folder_with_a_git_entry()
    {
        string deep = Directory.CreateDirectory(Path.Combine(Shop, "a", "b")).FullName;

        VerdictInputs.RepositoryOf(deep).ShouldBe(_root);
    }

    [Fact]
    public async Task An_application_without_a_list_of_its_parts_has_no_dependencies() =>
        (await new VerdictInputs(Shop, []).OfApplication(Path.Combine(Shop, "Shop.Tests.dll"))).ShouldBeNull();
}
