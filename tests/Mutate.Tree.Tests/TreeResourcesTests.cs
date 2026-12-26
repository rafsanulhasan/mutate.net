using MutateNet.Testing;

namespace MutateNet.Tree.Tests;

/// <summary>Files that a language's module writes next to the mutated code.</summary>
public sealed class TreeResourcesTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-tree-resources-").FullName;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task They_are_written_when_they_differ()
    {
        string folder = Path.Combine(_root, "new", "folder");
        string path = Path.Combine(folder, "one.txt");
        await TreeResources.WriteAsync(GetType().Assembly, ["one.txt", "two.txt"], folder, Token);
        (await File.ReadAllTextAsync(path, Token), await File.ReadAllTextAsync(Path.Combine(folder, "two.txt"), Token)).ShouldBe(("first\n", "second\n"));

        // An unchanged file keeps its time, so a build does not start over.
        var old = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(path, old);
        await File.WriteAllTextAsync(Path.Combine(folder, "two.txt"), "changed", Token);
        await TreeResources.WriteAsync(GetType().Assembly, ["one.txt", "two.txt"], folder, Token);
        (File.GetLastWriteTimeUtc(path), await File.ReadAllTextAsync(Path.Combine(folder, "two.txt"), Token)).ShouldBe((old, "second\n"));
    }

    [Fact]
    public async Task What_is_missing_is_named()
    {
        (await Should.ThrowAsync<InvalidOperationException>(() => TreeResources.WriteAsync(GetType().Assembly, ["three.txt"], _root, Token))).Message.ShouldBe("The resource three.txt is missing.");
        (await Should.ThrowAsync<ArgumentNullException>(() => TreeResources.WriteAsync(null!, [], _root, Token))).ParamName.ShouldBe("assembly");
        (await Should.ThrowAsync<ArgumentNullException>(() => TreeResources.WriteAsync(GetType().Assembly, null!, _root, Token))).ParamName.ShouldBe("names");
    }

    [Fact]
    public Task The_callers_context_is_left_alone() =>
        new CallersContext().CheckAsync(() => TreeResources.WriteAsync(GetType().Assembly, ["one.txt"], _root, Token));
}
