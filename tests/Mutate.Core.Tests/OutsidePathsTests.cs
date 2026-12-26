using System.Text.RegularExpressions;
using MutateNet.Core;

namespace MutateNet.Core.Tests;

public sealed class OutsidePathsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-outside").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Only_paths_that_leave_the_copied_folder_become_absolute()
    {
        string root = Path.Combine(_root, "app");
        string copy = Path.Combine(_root, "copy.txt");
        File.WriteAllText(copy, "a=../shared; b=./own; c=../app/own; d=../../far/x;");

        OutsidePaths.MakeAbsolute(copy, Path.Combine(root, "p.txt"), root, new Regex("=(?<path>[^;]*);"));

        string parent = _root.Replace('\\', '/');
        string above = Path.GetDirectoryName(_root)!.Replace('\\', '/').TrimEnd('/');
        Assert.Equal($"a={parent}/shared; b=./own; c=../app/own; d={above}/far/x;", File.ReadAllText(copy));
    }

    [Fact]
    public void A_file_without_such_a_path_is_not_written()
    {
        string copy = Path.Combine(_root, "copy.txt");
        File.WriteAllText(copy, "a=./own;");
        var before = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(copy, before);

        OutsidePaths.MakeAbsolute(copy, Path.Combine(_root, "p.txt"), _root, new Regex("=(?<path>[^;]*);"));

        Assert.Equal(before, File.GetLastWriteTimeUtc(copy));
    }

    [Fact]
    public void A_pattern_is_needed() => Should.Throw<ArgumentNullException>(() => OutsidePaths.MakeAbsolute("a", "b", "c", null!)).ParamName.ShouldBe("pattern");
}
