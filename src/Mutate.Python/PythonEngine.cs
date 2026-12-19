using System.Runtime.InteropServices;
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
    public static PythonEngine Locate(string projectDirectory)
    {
        string core = LocateCore(Environment.GetEnvironmentVariable(CoreVariable))
            ?? throw new InvalidOperationException("The Python engine (mutate-py-core) was not found. Build rust/mutate-py-core, or set MUTATE_PY_CORE.");
        string python = LocatePython(projectDirectory, Environment.GetEnvironmentVariable(PythonVariable))
            ?? throw new InvalidOperationException("Python was not found. Create a virtual environment in the project (.venv), put python on the PATH, or set MUTATE_PYTHON.");
        return new PythonEngine(core, python);
    }

    internal static string? LocateCore(string? configured)
    {
        if (configured is { Length: > 0 })
        {
            return File.Exists(configured)
                ? Path.GetFullPath(configured)
                : throw new InvalidOperationException($"{CoreVariable} points to {configured}, which does not exist.");
        }

        string name = OperatingSystem.IsWindows() ? "mutate-py-core.exe" : "mutate-py-core";
        string bundled = Path.Combine(AppContext.BaseDirectory, "python", "native", RuntimeInformation.RuntimeIdentifier, name);
        if (File.Exists(bundled))
        {
            return bundled;
        }

        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string built = Path.Combine(directory.FullName, "rust", "mutate-py-core", "target", "release", name);
            if (File.Exists(built))
            {
                return built;
            }
        }

        return null;
    }

    internal static string? LocatePython(string projectDirectory, string? configured)
    {
        if (configured is { Length: > 0 })
        {
            return File.Exists(configured)
                ? Path.GetFullPath(configured)
                : throw new InvalidOperationException($"{PythonVariable} points to {configured}, which does not exist.");
        }

        foreach (string environment in new[] { ".venv", "venv" })
        {
            string candidate = OperatingSystem.IsWindows()
                ? Path.Combine(projectDirectory, environment, "Scripts", "python.exe")
                : Path.Combine(projectDirectory, environment, "bin", "python");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        string[] names = OperatingSystem.IsWindows() ? ["python.exe", "python3.exe"] : ["python3", "python"];
        foreach (string directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (string name in names)
            {
                string candidate = Path.Combine(directory.Trim('"'), name);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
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
