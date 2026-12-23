using System.Text.Json;

namespace MutateNet.Testing;

/// <summary>A copy of tests/FakeProgram in its own folder: give it answers, start it, then look at its calls.</summary>
public sealed class FakeCommand : IDisposable
{
    private const string Program = "FakeProgram";
    private readonly string _folder = Directory.CreateTempSubdirectory("mutate-fake-").FullName;

    /// <summary>Copies the program and sets what it answers.</summary>
    public FakeCommand(params FakeAnswer[] answers)
    {
        string executable = Program + (OperatingSystem.IsWindows() ? ".exe" : "");
        foreach (string file in new[] { executable, Program + ".dll", Program + ".runtimeconfig.json" })
        {
            File.Copy(Path.Combine(AppContext.BaseDirectory, file), Path.Combine(_folder, file));
        }

        FilePath = Path.Combine(_folder, executable);
        Answer(answers);
    }

    /// <summary>The program to start.</summary>
    public string FilePath { get; }

    /// <summary>Its calls so far that ended by themselves, in the order they started.</summary>
    public IReadOnlyList<FakeCall> Calls =>
    [
        .. Directory.GetFiles(_folder, "*.call")
            .Select(f => JsonSerializer.Deserialize<FakeCall>(File.ReadAllText(f))!)
            .OrderBy(c => c.Started),
    ];

    /// <summary>Replaces the answers.</summary>
    public void Answer(params FakeAnswer[] answers) =>
        File.WriteAllText(Path.Combine(_folder, "fake.json"), JsonSerializer.Serialize(answers));

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Windows keeps a program's file locked for a moment after it ends; the folder is in the temp folder anyway.
        }
    }
}
