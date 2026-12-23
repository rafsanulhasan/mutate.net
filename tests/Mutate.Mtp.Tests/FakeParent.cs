using System.Diagnostics;
using System.Globalization;

namespace MutateNet.Mtp.Tests;

/// <summary>A program that starts a child and waits with it for a minute: tests/FakeTestApp in a folder of its own.</summary>
internal sealed class FakeParent : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-parent-").FullName;
    private Process[] _processes = [];

    public FakeParent()
    {
        string program = "FakeTestApp" + (OperatingSystem.IsWindows() ? ".exe" : "");
        foreach (string file in (string[])[program, "FakeTestApp.dll", "FakeTestApp.runtimeconfig.json", "FakeTestApp.deps.json", "Microsoft.Testing.Platform.dll"])
        {
            File.Copy(Path.Combine(AppContext.BaseDirectory, file), Path.Combine(_root, file));
        }

        File.WriteAllText(Path.Combine(_root, "starts-child"), "");
        FilePath = Path.Combine(_root, program);
    }

    public string FilePath { get; }

    /// <summary>Returns once both are running.</summary>
    public void WaitForChild()
    {
        string file = Path.Combine(_root, "processes");
        Assert.True(SpinWait.SpinUntil(() => File.Exists(file), TimeSpan.FromSeconds(30)));
        _processes = [.. File.ReadAllText(file).Split(' ').Select(id => Process.GetProcessById(int.Parse(id, CultureInfo.InvariantCulture)))];
    }

    public void AssertEnded() => Assert.All(_processes, p => Assert.True(p.WaitForExit(20_000)));

    public void Dispose()
    {
        foreach (Process process in _processes)
        {
            process.Kill();
            process.Dispose();
        }

        TestSandbox.TryDeleteDirectory(_root);
    }
}
