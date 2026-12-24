using System.Text.Json;
using MutateNet.Testing;

namespace MutateNet.FSharp.Tests;

/// <summary>
/// A folder with Calc.fsproj, a fake dotnet that answers for MSBuild and a fake dotnet that runs fsc. The project
/// looks built: its output and compiler are there.
/// </summary>
internal sealed class FakeProject : IDisposable
{
    public FakeProject()
    {
        Compiler = Write("fsc.dll", "");
        FilePath = Write("Calc.fsproj", "");
        Properties = new Dictionary<string, string>
        {
            ["TargetPath"] = Write("Calc.dll", ""),
            ["TargetFileName"] = "Calc.dll",
            ["TargetFrameworks"] = "",
            ["DotnetFscCompilerPath"] = Compiler,
            ["DOTNET_HOST_PATH"] = Fsc.FilePath,
        };
    }

    public string Folder { get; } = Directory.CreateTempSubdirectory("mutate-fsharp-").FullName;

    public string FilePath { get; }

    public string Compiler { get; }

    /// <summary>The dotnet command line: MSBuild and builds.</summary>
    public FakeCommand Dotnet { get; } = new();

    /// <summary>The dotnet host that runs fsc.dll.</summary>
    public FakeCommand Fsc { get; } = new(new FakeAnswer());

    /// <summary>What MSBuild says.</summary>
    public Dictionary<string, string> Properties { get; }

    public string PathOf(params string[] parts) => Path.Combine([Folder, .. parts]);

    public string Write(string name, string text)
    {
        string path = PathOf(name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    /// <summary>MSBuild's answer: <see cref="Properties"/> and the fsc arguments.</summary>
    public string Json(params string[] arguments) =>
        JsonSerializer.Serialize(new { Properties, Items = new { FscCommandLineArgs = arguments.Select(a => new { Identity = a }) } });

    /// <summary>Makes every call of MSBuild and of dotnet build give this answer.</summary>
    public void Answer(params string[] arguments) => Dotnet.Answer(new FakeAnswer { Output = Json(arguments) });

    public void Dispose()
    {
        Dotnet.Dispose();
        Fsc.Dispose();
        Directory.Delete(Folder, recursive: true);
    }
}
