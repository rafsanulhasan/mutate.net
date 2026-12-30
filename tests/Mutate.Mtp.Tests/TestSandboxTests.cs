namespace MutateNet.Mtp.Tests;

public sealed class TestSandboxTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "mutate-sandbox-" + Guid.NewGuid().ToString("N"));
    private readonly string _output;
    private readonly string _mutated;
    private readonly string _work;

    public TestSandboxTests()
    {
        _output = Directory.CreateDirectory(Path.Combine(_root, "bin")).FullName;
        Directory.CreateDirectory(Path.Combine(_output, "runtimes", "linux-x64"));
        File.WriteAllText(Path.Combine(_output, "Tests.dll"), "tests");
        File.WriteAllText(Path.Combine(_output, "Calc.dll"), "original");
        File.WriteAllText(Path.Combine(_output, "Calc.pdb"), "original pdb");
        File.WriteAllText(Path.Combine(_output, "xunit.core.dll"), "library");
        File.WriteAllText(Path.Combine(_output, "runtimes", "linux-x64", "native.so"), "native");
        File.WriteAllText(Path.Combine(_output, "appsettings.json"), "{}");
        string mutatedDirectory = Directory.CreateDirectory(Path.Combine(_root, "mutated")).FullName;
        _mutated = Path.Combine(mutatedDirectory, "Calc.dll");
        File.WriteAllText(_mutated, "mutated");
        File.WriteAllText(Path.ChangeExtension(_mutated, ".pdb"), "mutated pdb");
        _work = Path.Combine(_root, "work");
    }

    public void Dispose() => TestSandbox.TryDeleteDirectory(_root);

    [Fact]
    public void The_sandbox_has_the_mutated_assembly_and_the_original_output_is_untouched()
    {
        string application = TestSandbox.Create(Path.Combine(_output, "Tests.dll"), _mutated, _work, out SandboxStats stats);

        string sandbox = Path.GetDirectoryName(application)!;
        Assert.Equal("mutated", File.ReadAllText(Path.Combine(sandbox, "Calc.dll")));
        Assert.Equal("mutated pdb", File.ReadAllText(Path.Combine(sandbox, "Calc.pdb")));
        Assert.Equal("native", File.ReadAllText(Path.Combine(sandbox, "runtimes", "linux-x64", "native.so")));
        Assert.Equal("original", File.ReadAllText(Path.Combine(_output, "Calc.dll")));
        Assert.Equal("original pdb", File.ReadAllText(Path.Combine(_output, "Calc.pdb")));
        Assert.Equal(6, stats.LinkedFiles + stats.CopiedFiles + 2);
    }

    [Fact]
    public void Assemblies_are_hard_linked_so_the_sandbox_takes_no_space_for_them()
    {
        string application = TestSandbox.Create(Path.Combine(_output, "Tests.dll"), _mutated, _work, out SandboxStats stats);

        // Tests.dll, xunit.core.dll and native.so; the mutated Calc.dll/.pdb are copies.
        Assert.Equal(3, stats.LinkedFiles);
        // A write through the link shows up in the original: they are one file.
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(application)!, "xunit.core.dll"), "changed");
        Assert.Equal("changed", File.ReadAllText(Path.Combine(_output, "xunit.core.dll")));
    }

    [Fact]
    public void Other_files_are_copied_so_a_test_writing_them_leaves_the_original_alone()
    {
        string application = TestSandbox.Create(Path.Combine(_output, "Tests.dll"), _mutated, _work);

        File.WriteAllText(Path.Combine(Path.GetDirectoryName(application)!, "appsettings.json"), "{\"changed\":true}");

        Assert.Equal("{}", File.ReadAllText(Path.Combine(_output, "appsettings.json")));
    }

    [Fact]
    public void Deleting_the_sandbox_keeps_the_original_output()
    {
        TestSandbox.Create(Path.Combine(_output, "Tests.dll"), _mutated, _work);

        Assert.True(TestSandbox.TryDeleteDirectory(_work));

        Assert.False(Directory.Exists(_work));
        Assert.Equal("library", File.ReadAllText(Path.Combine(_output, "xunit.core.dll")));
        Assert.Equal("original", File.ReadAllText(Path.Combine(_output, "Calc.dll")));
    }

    [Fact]
    public void A_second_sandbox_replaces_the_first()
    {
        TestSandbox.Create(Path.Combine(_output, "Tests.dll"), _mutated, _work);
        File.WriteAllText(Path.Combine(_work, TestSandbox.DirectoryName, "leftover.txt"), "x");

        TestSandbox.Create(Path.Combine(_output, "Tests.dll"), _mutated, _work);

        Assert.False(File.Exists(Path.Combine(_work, TestSandbox.DirectoryName, "leftover.txt")));
        Assert.Equal("mutated", File.ReadAllText(Path.Combine(_work, TestSandbox.DirectoryName, "Calc.dll")));
    }

    private static bool Copies(string link, string existing) => false;

    [Fact]
    public void The_counts_say_what_was_linked_and_copied()
    {
        var links = new List<string>();
        TestSandbox.Create(Path.Combine(_output, "Tests.dll"), [_mutated], _work, (link, existing) =>
        {
            links.Add($"{Path.GetFileName(existing)} {existing == Path.Combine(_output, Path.GetRelativePath(Path.Combine(_work, "sandbox"), link))}");
            File.Copy(existing, link);
            return true;
        }, out SandboxStats stats);

        // "tests", "library" and "native"; "{}", "mutated" and "mutated pdb".
        Assert.Equal(new SandboxStats(3, 1, 5 + 7 + 6, 2 + 7 + 11), stats);
        Assert.Equal(["Tests.dll True", "native.so True", "xunit.core.dll True"], links.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Files_are_copied_where_links_do_not_work_and_only_one_is_tried()
    {
        int tries = 0;
        string application = TestSandbox.Create(Path.Combine(_output, "Tests.dll"), [_mutated], _work, (_, _) =>
        {
            tries++;
            return false;
        }, out SandboxStats stats);

        Assert.Equal(1, tries);
        Assert.Equal(new SandboxStats(0, 4, 0, 5 + 7 + 6 + 2 + 7 + 11), stats);
        Assert.Equal("tests", File.ReadAllText(application));
        Assert.Equal("library", File.ReadAllText(Path.Combine(_work, "sandbox", "xunit.core.dll")));
    }

    [Fact]
    public void Every_kind_of_assembly_and_library_is_linked_whatever_its_case()
    {
        foreach (string name in (string[])["a.DLL", "b.exe", "c.pdb", "d.so", "e.dylib", "f.a", "g.txt", "h"])
        {
            File.WriteAllText(Path.Combine(_output, "runtimes", name), "");
        }

        var links = new List<string>();
        TestSandbox.Create(Path.Combine(_output, "Tests.dll"), [_mutated], _work, (link, _) =>
        {
            links.Add(Path.GetFileName(link));
            return true;
        }, out _);

        Assert.Equal(["Tests.dll", "a.DLL", "b.exe", "c.pdb", "d.so", "e.dylib", "f.a", "native.so", "xunit.core.dll"], links.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Read_only_files_are_copied_and_do_not_stop_the_delete()
    {
        string library = Path.Combine(_output, "xunit.core.dll");
        File.SetAttributes(library, FileAttributes.ReadOnly);
        try
        {
            TestSandbox.Create(Path.Combine(_output, "Tests.dll"), _mutated, _work, out SandboxStats stats);
            string copy = Path.Combine(_work, "sandbox", "xunit.core.dll");
            Assert.Equal(2, stats.LinkedFiles);
            Assert.True((File.GetAttributes(copy) & FileAttributes.ReadOnly) != 0);

            Assert.Equal(_work, TestSandbox.Writable(_work));
            Assert.True((File.GetAttributes(copy) & FileAttributes.ReadOnly) == 0);
            Assert.True((File.GetAttributes(library) & FileAttributes.ReadOnly) != 0);
            Assert.True(TestSandbox.TryDeleteDirectory(_work));
        }
        finally
        {
            File.SetAttributes(library, FileAttributes.Normal);
        }
    }

    [Fact]
    public void Several_mutated_assemblies_go_in_and_those_the_tests_lack_are_left_out()
    {
        string other = Path.Combine(_root, "mutated", "Other.dll");
        string tests = Path.Combine(_root, "mutated", "xunit.core.dll");
        File.WriteAllText(other, "other");
        File.WriteAllText(tests, "changed");
        File.WriteAllText(Path.Combine(_output, "xunit.core.pdb"), "stale");

        TestSandbox.Create(Path.Combine(_output, "Tests.dll"), [other, tests, _mutated], _work, Copies, out _);

        string sandbox = Path.Combine(_work, "sandbox");
        Assert.Equal("changed", File.ReadAllText(Path.Combine(sandbox, "xunit.core.dll")));
        Assert.Equal("mutated", File.ReadAllText(Path.Combine(sandbox, "Calc.dll")));
        Assert.False(File.Exists(Path.Combine(sandbox, "Other.dll")));
        // The original's symbols do not match the mutated assembly.
        Assert.False(File.Exists(Path.Combine(sandbox, "xunit.core.pdb")));
    }

    [Fact]
    public void Tests_without_the_project_under_test_are_refused()
    {
        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() =>
            TestSandbox.Create(Path.Combine(_output, "Tests.dll"), ["/x/One.dll", "/x/Two.dll"], _work, out _));

        Assert.Equal($"One.dll, Two.dll is not in the test output {_output}. Does the test project reference the project being mutated?", ex.Message);
        Assert.Equal("mutatedAssemblyPaths", Assert.Throws<ArgumentNullException>(() => TestSandbox.Create(Path.Combine(_output, "Tests.dll"), null!, _work, Copies, out _)).ParamName);
        ArgumentException noFile = Assert.Throws<ArgumentException>(() => TestSandbox.Create(Path.GetPathRoot(_output)!, [_mutated], _work, Copies, out _));
        Assert.StartsWith("The test application path has no directory.", noFile.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(_work));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_directory_in_use_is_tried_five_times(bool denied)
    {
        var waits = new List<int>();
        int tries = 0;
        void Delete(string directory)
        {
            Assert.Equal("work", directory);
            tries++;
            throw denied ? new UnauthorizedAccessException() : new IOException();
        }

        Assert.False(TestSandbox.TryDeleteDirectory("work", Delete, waits.Add));

        Assert.Equal(5, tries);
        Assert.Equal([100, 200, 300, 400], waits);
    }

    [Fact]
    public void A_directory_that_is_free_the_second_time_is_deleted()
    {
        int tries = 0;

        Assert.True(TestSandbox.TryDeleteDirectory("work", _ => ThrowIf(++tries == 1), _ => { }));

        Assert.Equal(2, tries);

        static void ThrowIf(bool busy)
        {
            if (busy)
            {
                throw new IOException();
            }
        }
    }

    [Fact]
    public void A_link_is_asked_from_the_system_there_is()
    {
        string existing = Path.Combine(_output, "Tests.dll");
        string link = Path.Combine(_root, "link.dll");

        // The other system's function is not there.
        Assert.False(TestSandbox.TryCreateHardLink(link, existing, !OperatingSystem.IsWindows()));
        Assert.False(File.Exists(link));
        Assert.True(TestSandbox.TryCreateHardLink(link, existing, OperatingSystem.IsWindows()));
        Assert.Equal("tests", File.ReadAllText(link));
        // Already there.
        Assert.False(TestSandbox.TryCreateHardLink(link, existing, OperatingSystem.IsWindows()));
    }

    [Fact]
    public void Deleting_what_is_not_there_is_done()
    {
        Assert.True(TestSandbox.TryDeleteDirectory(_work));
    }

    [Theory]
    [InlineData("bin/Release/net10.0", "bin/*/net10.0")]
    [InlineData("bin/x64/Release/net10.0/linux-x64", "bin/x64/Release/*/linux-x64")]
    [InlineData("artifacts/bin/Shop.Tests/release_net10.0", "artifacts/bin/*/release_net10.0")]
    [InlineData("bin/Release", "bin/*")]
    public void The_copy_of_an_output_under_bin_is_equally_deep_so_that_paths_from_it_still_lead_to_the_project(string output, string expected)
    {
        string application = OutputAt(output);
        string files = Directory.CreateDirectory(Path.Combine(_root, "project", "TestFiles")).FullName;
        string upwards = Path.Combine([.. Enumerable.Repeat("..", output.Split('/').Length), "TestFiles"]);

        string copy = Path.GetDirectoryName(TestSandbox.Create(application, _mutated, _work))!;

        string id = Path.GetFileName(File.ReadAllText(Path.Combine(_work, TestSandbox.PointerName)));
        Assert.Multiple(
            () => id.ShouldStartWith("mutate-"),
            () => copy.ShouldBe(Path.GetFullPath(Path.Combine(_root, "project", expected.Replace("*", id, StringComparison.Ordinal)))),
            () => Path.GetFullPath(Path.Combine(copy, upwards)).ShouldBe(files),
            () => File.ReadAllText(Path.Combine(copy, "Calc.dll")).ShouldBe("mutated"),
            () => Directory.Exists(Path.Combine(_work, TestSandbox.DirectoryName)).ShouldBeFalse());

        TestSandbox.TryDeleteDirectory(_work).ShouldBeTrue();

        Assert.Multiple(
            () => Directory.Exists(copy).ShouldBeFalse(),
            () => Directory.GetDirectories(Path.Combine(_root, "project"), "mutate-*", SearchOption.AllDirectories).ShouldBeEmpty(),
            () => File.ReadAllText(Path.Combine(Path.GetDirectoryName(application)!, "Calc.dll")).ShouldBe("original"));
    }

    [Theory]
    [InlineData("out/net10.0")]
    [InlineData("bin/a/b/c/out/net10.0")]
    public void The_copy_of_an_output_elsewhere_goes_into_the_working_directory(string output)
    {
        string application = OutputAt(output);

        TestSandbox.Create(application, _mutated, _work).ShouldBe(Path.Combine(_work, TestSandbox.DirectoryName, "Tests.dll"));

        File.Exists(Path.Combine(_work, TestSandbox.PointerName)).ShouldBeFalse();
    }

    [Fact]
    public void Runs_side_by_side_have_a_copy_each_and_the_next_run_replaces_what_a_killed_one_left()
    {
        string application = OutputAt("bin/Release/net10.0");
        string first = TestSandbox.Create(application, _mutated, _work);
        string second = TestSandbox.Create(application, _mutated, Path.Combine(_root, "other"));
        string leftOver = Path.Combine(Path.GetDirectoryName(first)!, "left-over.txt");
        File.WriteAllText(leftOver, "x");

        string again = TestSandbox.Create(application, _mutated, _work);

        Assert.Multiple(
            () => second.ShouldNotBe(first),
            () => again.ShouldBe(first),
            () => File.Exists(leftOver).ShouldBeFalse(),
            () => File.Exists(second).ShouldBeTrue());
    }

    [Fact]
    public void A_file_that_names_another_folder_deletes_nothing_there()
    {
        string other = Directory.CreateDirectory(Path.Combine(_root, "mutate-0123456789ab")).FullName;
        Directory.CreateDirectory(_work);
        File.WriteAllText(Path.Combine(_work, TestSandbox.PointerName), other);

        TestSandbox.TryDeleteDirectory(_work).ShouldBeTrue();

        Directory.Exists(other).ShouldBeTrue();
    }

    [Fact]
    public void Where_no_folder_can_be_made_beside_the_output_the_copy_goes_into_the_working_directory()
    {
        string application = OutputAt("bin/Release/net10.0");
        (string folder, _) = TestSandbox.Beside(Path.GetDirectoryName(application)!, _work)!.Value;
        // A file in the way stands for a folder that may not be written.
        File.WriteAllText(folder, "");

        TestSandbox.Create(application, _mutated, _work).ShouldBe(Path.Combine(_work, TestSandbox.DirectoryName, "Tests.dll"));
    }

    private string OutputAt(string folder)
    {
        string output = Directory.CreateDirectory(Path.Combine(_root, "project", folder)).FullName;
        File.WriteAllText(Path.Combine(output, "Tests.dll"), "tests");
        File.WriteAllText(Path.Combine(output, "Calc.dll"), "original");
        return Path.Combine(output, "Tests.dll");
    }
}
