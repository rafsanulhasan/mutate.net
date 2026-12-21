using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace MutateNet.Mtp;

/// <summary>
/// Reads the project list of a Visual Studio solution: the classic <c>.sln</c> text format and the XML <c>.slnx</c>
/// format. Only the project paths are read (solution folders, configurations and items are not needed), so a
/// small reflection-free parser does instead of a package.
/// </summary>
public static partial class SolutionFile
{
    /// <summary>True when the path names a .sln or .slnx file.</summary>
    public static bool IsSolution(string path) =>
        path.EndsWith(".sln", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The full paths of the projects the solution lists, in the order it lists them, without duplicates.
    /// Solution folders are left out; every project file is returned, whatever its language.
    /// </summary>
    public static IReadOnlyList<string> ReadProjects(string solutionPath)
    {
        string full = Path.GetFullPath(solutionPath);
        string directory = Path.GetDirectoryName(full)!;
        IEnumerable<string> paths = full.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase)
            ? ReadSlnx(File.ReadAllText(full))
            : ReadSln(File.ReadAllText(full));
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var projects = new List<string>();
        foreach (string path in paths)
        {
            string project = Path.GetFullPath(Path.Combine(directory, path.Replace('\\', Path.DirectorySeparatorChar)));
            if (seen.Add(project))
            {
                projects.Add(project);
            }
        }

        return projects;
    }

    /// <summary>The project paths of an .slnx document, as written (relative to the solution's folder).</summary>
    internal static IEnumerable<string> ReadSlnx(string text)
    {
        XDocument document = XDocument.Parse(text);
        return document.Descendants()
            .Where(e => e.Name.LocalName == "Project")
            .Select(e => e.Attribute("Path")?.Value)
            .OfType<string>()
            .Where(p => p.Length > 0)
            .ToList();
    }

    /// <summary>
    /// The project paths of an .sln document, as written. A project line reads
    /// <c>Project("{type}") = "Name", "relative\path.csproj", "{id}"</c>; solution folders use their name as the path
    /// and have no file extension, so they are left out.
    /// </summary>
    internal static IEnumerable<string> ReadSln(string text)
    {
        var paths = new List<string>();
        foreach (Match match in ProjectLine().Matches(text))
        {
            string type = match.Groups["type"].Value;
            string path = match.Groups["path"].Value.Trim();
            if (!string.Equals(type, SolutionFolderType, StringComparison.OrdinalIgnoreCase) && Path.HasExtension(path))
            {
                paths.Add(path);
            }
        }

        return paths;
    }

    private const string SolutionFolderType = "{2150E333-8FDC-42A3-9474-1A3956D46DE8}";

    [GeneratedRegex(@"^\s*Project\(""(?<type>[^""]*)""\)\s*=\s*""[^""]*""\s*,\s*""(?<path>[^""]+)""", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex ProjectLine();
}
