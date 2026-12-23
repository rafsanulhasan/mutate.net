using MutateNet.Core;

namespace MutateNet.Python;

/// <summary>The tools a Python run needs: the mutate-py-core engine and the Python that runs the project's tests.</summary>
/// <param name="CorePath">The mutate-py-core binary.</param>
/// <param name="PythonPath">The Python interpreter (with pytest).</param>
public sealed record PythonEngine(string CorePath, string PythonPath)
{
    /// <summary>Points at a mutate-py-core binary to use instead of the one shipped with the tool.</summary>
    public const string CoreVariable = "MUTATE_PY_CORE";

    /// <summary>Points at the Python to run the tests with.</summary>
    public const string PythonVariable = "MUTATE_PYTHON";

    /// <summary>
    /// Finds the engine and Python: <c>MUTATE_PYTHON</c>, else the project's virtual environment (.venv or venv),
    /// else python on the PATH.
    /// </summary>
    public static PythonEngine Locate(string projectDirectory) => Locate(projectDirectory, Environment.GetEnvironmentVariable, AppContext.BaseDirectory);

    /// <summary><see cref="Locate(string)"/> with the given environment and tool folder.</summary>
    internal static PythonEngine Locate(string projectDirectory, Func<string, string?> variable, string toolDirectory)
    {
        string core = LocateCore(variable(CoreVariable), toolDirectory)
            ?? throw new InvalidOperationException("The Python engine (mutate-py-core) was not found. Build rust/mutate-py-core, or set MUTATE_PY_CORE.");
        string python = LocatePython(projectDirectory, variable)
            ?? throw new InvalidOperationException("Python was not found. Create a virtual environment in the project (.venv), put python on the PATH, or set MUTATE_PYTHON.");
        return new PythonEngine(core, python);
    }

    private static string? LocateCore(string? configured, string toolDirectory)
    {
        if (configured is { Length: > 0 })
        {
            return File.Exists(configured)
                ? Path.GetFullPath(configured)
                : throw new InvalidOperationException($"{CoreVariable} points to {configured}, which does not exist.");
        }

        string name = Platform.Executable("mutate-py-core", OperatingSystem.IsWindows());
        string? bundled = NativeBinaries.Bundled("python", name, toolDirectory);
        if (bundled is not null)
        {
            return bundled;
        }

        for (DirectoryInfo? directory = new(toolDirectory); directory is not null; directory = directory.Parent)
        {
            string built = Path.Combine(directory.FullName, "rust", "mutate-py-core", "target", "release", name);
            if (File.Exists(built))
            {
                return built;
            }
        }

        return null;
    }

    private static string? LocatePython(string projectDirectory, Func<string, string?> variable)
    {
        if (variable(PythonVariable) is { Length: > 0 } configured)
        {
            return File.Exists(configured)
                ? Path.GetFullPath(configured)
                : throw new InvalidOperationException($"{PythonVariable} points to {configured}, which does not exist.");
        }

        string[] folders = variable("PATH")?.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries) ?? [];
        return Candidates(projectDirectory, folders, OperatingSystem.IsWindows()).FirstOrDefault(File.Exists);
    }

    /// <summary>Where a project's Python can be, best first: its virtual environment, then the PATH's folders.</summary>
    internal static IEnumerable<string> Candidates(string projectDirectory, IEnumerable<string> folders, bool windows)
    {
        string inEnvironment = windows ? Path.Combine("Scripts", "python.exe") : Path.Combine("bin", "python");
        string[] names = windows ? ["python.exe", "python3.exe"] : ["python3", "python"];
        return
        [
            Path.Combine(projectDirectory, ".venv", inEnvironment),
            Path.Combine(projectDirectory, "venv", inEnvironment),
            .. folders.SelectMany(folder => names.Select(name => Path.Combine(folder.Trim('"'), name))),
        ];
    }

    /// <summary>The engine arguments that select files and mutators.</summary>
    internal static IEnumerable<string> FilterArguments(MutationFilter filter)
    {
        foreach (string glob in filter.IncludeFiles)
        {
            yield return "--mutate";
            yield return glob;
        }

        foreach (string glob in filter.ExcludeFiles)
        {
            yield return "--mutate";
            yield return "!" + glob;
        }

        foreach (string mutator in filter.ExcludeMutators)
        {
            yield return "--exclude-mutator";
            yield return mutator;
        }
    }

    /// <summary>Runs the engine and returns its standard output, or throws with its error output.</summary>
    internal async Task<string> RunCoreAsync(IEnumerable<string> arguments, string workingDirectory, CancellationToken cancellationToken)
    {
        ProcessResult result = await ProcessRunner.RunAsync(CorePath, arguments, workingDirectory, null, null, cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0
            ? result.Output
            : throw new InvalidOperationException($"mutate-py-core failed: {result.Error.Trim()}");
    }
}
