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
}
