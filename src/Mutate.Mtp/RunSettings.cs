using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using MutateNet.Core;

namespace MutateNet.Mtp;

/// <summary>
/// A <c>.runsettings</c> file, applied as far as it says how tests run: environment variables, the test case filter,
/// adapter folders, test run parameters and the sections of the test framework. Loggers, data collectors, the results
/// folder and the limits of a whole session belong to one plain test run, and are left out.
/// </summary>
public sealed class RunSettings
{
    /// <summary>Where the adapters of MSTest and NUnit look for a file when they run on Microsoft.Testing.Platform.</summary>
    internal const string FileVariable = "TESTINGPLATFORM_VSTESTBRIDGE_RUNSETTINGS_FILE";

    /// <summary>The same with the settings themselves, which wins over the file.</summary>
    internal const string TextVariable = "TESTINGPLATFORM_EXPERIMENTAL_VSTEST_RUNSETTINGS";

    private const string Root = "RunSettings";
    private const string Configuration = "RunConfiguration";

    private static readonly string[] s_leftOutSections = ["LoggerRunSettings", "DataCollectionRunSettings", "InProcDataCollectionRunSettings"];

    // Not passed on: read here (the first three), set by the host itself, or meant for one plain run.
    private static readonly string[] s_ownSettings = ["EnvironmentVariables", "TestCaseFilter", "TestAdaptersPaths", "DesignMode", "CollectSourceInformation"];
    private static readonly string[] s_leftOutSettings = ["ResultsDirectory", "TestSessionTimeout", "TargetPlatform", "DotNetHostPath"];

    // Files that show that the tests run through an adapter written for VSTest, which reads the settings on
    // Microsoft.Testing.Platform too. xUnit v3 and TUnit have none.
    private static readonly string[] s_adapterFiles =
        ["Microsoft.Testing.Extensions.VSTestBridge.dll", "MSTest.TestAdapter.dll", "Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.dll", "NUnit3.TestAdapter.dll"];

    private readonly XDocument _document;

    private RunSettings(string path, string text, XDocument document)
    {
        Path = path;
        _document = document;
        // The text, not the path or the line ends: a verdict can be reused on another machine.
        Fingerprint = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.Replace("\r\n", "\n", StringComparison.Ordinal))))[..16];

        string folder = System.IO.Path.GetDirectoryName(path)!;
        XElement root = document.Root!;
        XElement? configuration = root.Element(Configuration);
        if (configuration is not null)
        {
            var variables = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (XElement variable in configuration.Element("EnvironmentVariables")?.Elements() ?? [])
            {
                variables.TryAdd(variable.Name.LocalName, variable.Value);
            }

            EnvironmentVariables = variables;
            AdapterFolders = [.. (configuration.Element("TestAdaptersPaths")?.Value ?? "")
                .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(p => FullPath(p, folder))];
            if (configuration.Element("TestCaseFilter")?.Value is { } filter && !string.IsNullOrWhiteSpace(filter))
            {
                Filter = TestFilter.TryParse(filter.Trim(), out TestFilter? parsed, out string? error)
                    ? parsed
                    : throw new InvalidDataException($"{path}: TestCaseFilter: {error}");
            }
        }

        LeftOut = [.. s_leftOutSections.Where(s => root.Element(s) is not null), .. s_leftOutSettings.Where(s => configuration?.Element(s) is not null)];
        foreach (XElement element in s_leftOutSections.Select(s => root.Element(s))
            .Concat(s_ownSettings.Concat(s_leftOutSettings).Select(s => configuration?.Element(s))).OfType<XElement>().ToArray())
        {
            element.Remove();
        }

        if (root.Element("MSTest")?.Element("SettingsFile") is { } settingsFile && !string.IsNullOrWhiteSpace(settingsFile.Value))
        {
            settingsFile.Value = FullPath(settingsFile.Value.Trim(), folder);
        }

        // As vstest.console adds it: adapters find the paths in their own section with it.
        root.Add(new XElement("RunSettingsDirectory", folder));
    }

    /// <summary>The full path of the file.</summary>
    public string Path { get; }

    /// <summary>What the test process finds in its environment besides what this process has.</summary>
    public IReadOnlyDictionary<string, string> EnvironmentVariables { get; } = new Dictionary<string, string>();

    /// <summary>The tests to run (<c>TestCaseFilter</c>); null for all.</summary>
    public TestFilter? Filter { get; }

    /// <summary>More folders with VSTest adapters, as full paths.</summary>
    public IReadOnlyList<string> AdapterFolders { get; } = [];

    /// <summary>The sections and settings of the file that have no effect here.</summary>
    public IReadOnlyList<string> LeftOut { get; }

    /// <summary>Changes with the content of the file.</summary>
    public string Fingerprint { get; }

    /// <summary>Reads a file. Throws <see cref="InvalidDataException"/>, saying why, when it cannot be used.</summary>
    public static RunSettings Load(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        string full = System.IO.Path.GetFullPath(path);
        try
        {
            string text = File.ReadAllText(full);
            XDocument document = XDocument.Parse(text);
            return document.Root!.Name == Root
                ? new RunSettings(full, text, document)
                : throw new InvalidDataException($"{full} is not a .runsettings file: its root element is <{document.Root.Name.LocalName}>, not <{Root}>.");
        }
        catch (XmlException ex)
        {
            throw new InvalidDataException($"{full} is not valid XML: {ex.Message}", ex);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new InvalidDataException($"The .runsettings file {full} does not exist.", ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InvalidDataException($"{full} cannot be read: {ex.Message}", ex);
        }
    }

    /// <summary>The tests that both <paramref name="filter"/> and the file select, as <c>dotnet test --filter</c> combines them; null for all.</summary>
    public TestFilter? Combine(TestFilter? filter) =>
        filter is null ? Filter : Filter is null ? filter : filter.CombineWith(Filter);

    /// <summary>
    /// True when the tests' framework reads the whole file. Otherwise (xUnit v3 and TUnit on Microsoft.Testing.Platform)
    /// only the environment variables and the filter have an effect.
    /// </summary>
    public static bool IsReadByFramework(string testApplication) =>
        !WasmTestApplication.Is(testApplication)
        && (VsTestHost.IsVsTestProject(testApplication)
            || Array.Exists(s_adapterFiles, f => File.Exists(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(testApplication)!, f))));

    /// <summary>What VSTest's host gets for a test application, with or without a file.</summary>
    internal static string ForVsTest(RunSettings? settings, string resultsDirectory)
    {
        XElement root = settings is null ? new XElement(Root) : new XElement(settings._document.Root!);
        if (root.Element(Configuration) is not { } configuration)
        {
            configuration = new XElement(Configuration);
            root.AddFirst(configuration);
        }

        // Design mode is how Test Explorer runs: xUnit then rebuilds the requested tests from their test cases instead
        // of finding every test again for each request.
        configuration.Add(new XElement("ResultsDirectory", resultsDirectory), new XElement("DesignMode", "True"), new XElement("CollectSourceInformation", "True"));
        return root.ToString(SaveOptions.DisableFormatting);
    }

    /// <summary>
    /// Writes what an adapter on Microsoft.Testing.Platform reads. The environment variables are not in it: the platform
    /// would start the tests in a second process to set them.
    /// </summary>
    internal void WriteForMtp(string path) => File.WriteAllText(path, _document.Root!.ToString(SaveOptions.DisableFormatting));

    private static string FullPath(string path, string folder) =>
        System.IO.Path.GetFullPath(System.IO.Path.Combine(folder, Native(Environment.ExpandEnvironmentVariables(path))));

    /// <summary>Backslashes are common in these files and in project files, and no separator outside Windows.</summary>
    private static string Native(string path) => path.Replace('\\', System.IO.Path.DirectorySeparatorChar);

    /// <summary>The files that a project names, from the MSBuild properties in <paramref name="json"/> (<c>-getProperty</c>'s output).</summary>
    internal static ProjectRunSettings FromProperties(string json, string projectPath)
    {
        int start = json.IndexOf('{', StringComparison.Ordinal);
        int end = json.LastIndexOf('}');
        if (start < 0 || end < start)
        {
            return ProjectRunSettings.None;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(json.AsMemory(start, end + 1 - start));
            JsonElement properties = document.RootElement.GetProperty("Properties");
            string folder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(projectPath))!;
            string? File(string? path) => string.IsNullOrWhiteSpace(path) ? null : System.IO.Path.GetFullPath(System.IO.Path.Combine(folder, Native(path.Trim())));
            string? Property(string name) => properties.GetProperty(name).GetString();
            string? vsTest = File(Property("VSTestSetting")) ?? File(Property("RunSettingsFilePath"));
            return new ProjectRunSettings(vsTest, File(SettingsArgument(Property("TestingPlatformCommandLineArguments") ?? "")) ?? vsTest);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return ProjectRunSettings.None;
        }
    }

    /// <summary>The value of <c>--settings</c> in the arguments a project passes to Microsoft.Testing.Platform.</summary>
    internal static string? SettingsArgument(string arguments)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        bool quoted = false;
        foreach (char c in arguments + " ")
        {
            if (c == '"')
            {
                quoted = !quoted;
            }
            else if (!char.IsWhiteSpace(c) || quoted)
            {
                word.Append(c);
            }
            else if (word.Length > 0)
            {
                words.Add(word.ToString());
                word.Clear();
            }
        }

        const string Option = "--settings";
        int index = words.FindIndex(w => w == Option || w.StartsWith(Option + "=", StringComparison.Ordinal) || w.StartsWith(Option + ":", StringComparison.Ordinal));
        return index < 0 ? null
            : words[index].Length > Option.Length ? words[index][(Option.Length + 1)..]
            : index + 1 < words.Count ? words[index + 1] : null;
    }
}

/// <summary>The .runsettings files a test project names itself, as full paths.</summary>
/// <param name="VsTest">For VSTest: <c>VSTestSetting</c>, else <c>RunSettingsFilePath</c>.</param>
/// <param name="Mtp">For Microsoft.Testing.Platform: <c>--settings</c> in <c>TestingPlatformCommandLineArguments</c>, else as for VSTest.</param>
public sealed record ProjectRunSettings(string? VsTest, string? Mtp)
{
    /// <summary>A project that names none.</summary>
    public static ProjectRunSettings None { get; } = new(null, null);

    /// <summary>The one for a built test application of the project; null for none.</summary>
    public string? For(string testApplication) =>
        VsTest == Mtp ? VsTest : VsTestHost.IsVsTestProject(testApplication) ? VsTest : Mtp;
}
