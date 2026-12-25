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
        Assert.Equal(("first\n", "second\n"), (await File.ReadAllTextAsync(path, Token), await File.ReadAllTextAsync(Path.Combine(folder, "two.txt"), Token)));

        // An unchanged file keeps its time, so a build does not start over.
        var old = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(path, old);
        await File.WriteAllTextAsync(Path.Combine(folder, "two.txt"), "changed", Token);
        await TreeResources.WriteAsync(GetType().Assembly, ["one.txt", "two.txt"], folder, Token);
        Assert.Equal((old, "second\n"), (File.GetLastWriteTimeUtc(path), await File.ReadAllTextAsync(Path.Combine(folder, "two.txt"), Token)));
    }

    [Fact]
    public async Task What_is_missing_is_named()
    {
        Assert.Equal("The resource three.txt is missing.", (await Assert.ThrowsAsync<InvalidOperationException>(() => TreeResources.WriteAsync(GetType().Assembly, ["three.txt"], _root, Token))).Message);
        await Assert.ThrowsAsync<ArgumentNullException>("assembly", () => TreeResources.WriteAsync(null!, [], _root, Token));
        await Assert.ThrowsAsync<ArgumentNullException>("names", () => TreeResources.WriteAsync(GetType().Assembly, null!, _root, Token));
    }

    [Fact]
    public Task The_callers_context_is_left_alone() =>
        new CallersContext().CheckAsync(() => TreeResources.WriteAsync(GetType().Assembly, ["one.txt"], _root, Token));
}
