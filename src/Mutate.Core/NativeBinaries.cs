using System.Runtime.InteropServices;

namespace MutateNet.Core;

/// <summary>Finds the native engines that ship next to the tool, under &lt;language&gt;/native/&lt;rid&gt;/.</summary>
public static class NativeBinaries
{
    private const UnixFileMode Execute = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;

    /// <summary>
    /// Returns the bundled engine for the current platform, or null when the package has none for it.
    /// NuGet does not keep the execute bit when it extracts a tool package, so on Linux and macOS it is set here.
    /// </summary>
    public static string? Bundled(string language, string name) => Bundled(language, name, AppContext.BaseDirectory);

    /// <summary><see cref="Bundled(string, string)"/> for a tool in another folder.</summary>
    public static string? Bundled(string language, string name, string toolDirectory)
    {
        string path = Path.Combine(toolDirectory, language, "native", RuntimeInformation.RuntimeIdentifier, name);
        if (!File.Exists(path))
        {
            return null;
        }

        if (!OperatingSystem.IsWindows())
        {
            UnixFileMode mode = File.GetUnixFileMode(path);
            if ((mode & UnixFileMode.UserExecute) == 0)
            {
                try
                {
                    File.SetUnixFileMode(path, mode | Execute);
                }
                catch (UnauthorizedAccessException)
                {
                    // A shared, read-only tool folder: the start of the engine reports the problem.
                }
            }
        }

        return path;
    }
}
