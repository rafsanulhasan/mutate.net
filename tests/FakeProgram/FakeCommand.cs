using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace MutateNet.Testing;

/// <summary>A copy of tests/FakeProgram in its own folder: give it answers, start it, then look at its calls.</summary>
public sealed class FakeCommand : IDisposable
{
    private const string Program = "FakeProgram";
    private readonly string _folder;

    /// <summary>Copies the program and sets what it answers.</summary>
    public FakeCommand(params FakeAnswer[] answers)
        : this(Directory.CreateTempSubdirectory("mutate-fake-").FullName, answers)
    {
    }

    private FakeCommand(string folder, FakeAnswer[] answers)
    {
        _folder = folder;
        string executable = Program + (OperatingSystem.IsWindows() ? ".exe" : "");
        foreach (string file in new[] { executable, Program + ".dll", Program + ".runtimeconfig.json" })
        {
            File.Copy(Path.Combine(AppContext.BaseDirectory, file), Path.Combine(_folder, file));
        }

        FilePath = Path.Combine(_folder, executable);
        Answer(answers);
    }

    /// <summary>Copies the program into <paramref name="folder"/> under each of <paramref name="names"/>, as the tools of a toolchain are.</summary>
    public static FakeCommand Tools(string folder, IEnumerable<string> names, params FakeAnswer[] answers)
    {
        Directory.CreateDirectory(folder);
        var tools = new FakeCommand(folder, answers);
        foreach (string name in names)
        {
            File.Copy(tools.FilePath, Path.Combine(folder, name + (OperatingSystem.IsWindows() ? ".exe" : "")));
        }

        return tools;
    }

    /// <summary>The program to start.</summary>
    public string FilePath { get; }

    /// <summary>Its calls so far that ended by themselves, in the order they started.</summary>
    public IReadOnlyList<FakeCall> Calls => Read("*.call");

    /// <summary>All its calls so far, those still running or killed as well, in the order they started.</summary>
    public IReadOnlyList<FakeCall> Starts => Read("*.start");

    /// <summary>The lines of input that calls with <see cref="FakeAnswer.Replies"/> got so far, in order.</summary>
    public IReadOnlyList<string> Inputs => [.. Directory.GetFiles(_folder, "*.line").Order(StringComparer.Ordinal).Select(f => Encoding.UTF8.GetString(File.ReadAllBytes(f)))];

    /// <summary>Replaces the answers.</summary>
    public void Answer(params FakeAnswer[] answers) =>
        File.WriteAllText(Path.Combine(_folder, "fake.json"), JsonSerializer.Serialize(answers));

    /// <summary>Waits until a process has ended; false when it still runs after ten seconds.</summary>
    public static async Task<bool> EndsAsync(int processId)
    {
        for (int i = 0; i < 500; i++)
        {
            if (HasEnded(processId))
            {
                return true;
            }

            await Task.Delay(20).ConfigureAwait(false);
        }

        return false;
    }

    private static bool HasEnded(int processId)
    {
        try
        {
            // An ended process whose parent has not asked for its exit code yet is still listed, as a zombie.
            string status = $"/proc/{processId}/stat";
            using Process process = Process.GetProcessById(processId);
            return process.HasExited || (File.Exists(status) && File.ReadAllText(status).Contains(") Z ", StringComparison.Ordinal));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException)
        {
            return true;
        }
    }

    private List<FakeCall> Read(string pattern) =>
    [
        .. Directory.GetFiles(_folder, pattern)
            .Select(f => JsonSerializer.Deserialize<FakeCall>(ReadWhole(f))!)
            .OrderBy(c => c.Started),
    ];

    /// <summary>Reads a file that its writer, or a virus scanner on Windows, may still have open.</summary>
    private static string ReadWhole(string file)
    {
        for (int tries = 1; ; tries++)
        {
            try
            {
                return File.ReadAllText(file);
            }
            catch (IOException) when (tries < 100)
            {
                Thread.Sleep(20);
            }
        }
    }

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
