using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using MutateNet.Cpp;
using MutateNet.FSharp;
using MutateNet.Go;
using MutateNet.Java;
using MutateNet.JavaScript;
using MutateNet.Php;
using MutateNet.Mtp;
using MutateNet.Python;
using MutateNet.Rust;

namespace MutateNet.Cli;

/// <summary>
/// Which languages, test runners, test frameworks, reporters and tools a standalone install has. The installers
/// (build/installers/build.sh, which reads build/installers/mutate-net/components.tsv) let the user leave parts out, and mark each
/// installed part with a file in <c>components/</c> next to the tool: <c>components/core</c> holds one line that says
/// how to add a part ({0} is its name), <c>components/&lt;name&gt;</c> marks an installed part. The dotnet tool and a
/// source build have no such folder, and always have everything.
/// </summary>
internal sealed class InstalledComponents(string directory)
{
    /// <summary>The component of <c>report suggest-tests</c>.</summary>
    public const string SuggestTests = "tool-suggest-tests";

    /// <summary>The component of <c>--ts-checker</c>.</summary>
    public const string TypeScriptChecker = "tool-ts-checker";

    // The start of the name of an assembly that a test project using the framework references.
    private static readonly (string Assembly, string Component)[] s_testFrameworks =
    [
        ("xunit", "dotnet-framework-xunit"),
        ("nunit.framework", "dotnet-framework-nunit"),
        ("MSTest.TestFramework", "dotnet-framework-mstest"),
        ("Microsoft.VisualStudio.TestPlatform.TestFramework", "dotnet-framework-mstest"),
        ("TUnit", "dotnet-framework-tunit"),
        ("Bunit", "dotnet-framework-bunit"),
        ("FsCheck", "dotnet-framework-property"),
        ("CsCheck", "dotnet-framework-property"),
        ("NetArchTest", "dotnet-framework-architecture"),
        ("ArchUnitNET", "dotnet-framework-architecture"),
    ];

    private static readonly Dictionary<string, string> s_names = new(StringComparer.Ordinal)
    {
        ["csharp"] = "C# support",
        ["fsharp"] = "F# support",
        ["dotnet-runner-mtp"] = "Microsoft.Testing.Platform support",
        ["dotnet-runner-vstest"] = "VSTest support",
        ["dotnet-framework-xunit"] = "xUnit support",
        ["dotnet-framework-nunit"] = "NUnit support",
        ["dotnet-framework-mstest"] = "MSTest support",
        ["dotnet-framework-tunit"] = "TUnit support",
        ["dotnet-framework-bunit"] = "bUnit support",
        ["dotnet-framework-property"] = "FsCheck and CsCheck support",
        ["dotnet-framework-architecture"] = "NetArchTest and ArchUnitNET support",
        ["js"] = "JavaScript/TypeScript support",
        ["js-runner-vitest"] = "Vitest support",
        ["js-runner-jest"] = "Jest support",
        ["js-runner-karma"] = "Karma support",
        ["js-runner-tap"] = "node:test, node-tap and tape support",
        ["js-runner-command"] = "support for other test commands",
        ["js-framework-mocha"] = "Mocha support",
        ["js-framework-jasmine"] = "Jasmine support",
        ["js-framework-cucumber"] = "Cucumber support",
        ["python"] = "Python support",
        ["go"] = "Go support",
        ["rust"] = "Rust support",
        ["java"] = "Java support",
        ["cpp"] = "C, C++ and assembly support",
        ["php"] = "PHP support",
        ["wasm"] = "WebAssembly support",
        ["native"] = "machine code support",
        ["llvm"] = "LLVM IR support",
        ["reporter-html"] = "HTML reporter",
        ["reporter-markdown"] = "Markdown reporter",
        ["reporter-pdf"] = "PDF reporter",
        ["reporter-stryker"] = "Stryker reporter",
        ["reporter-toon"] = "TOON reporter",
        ["reporter-github"] = "GitHub reporter",
        ["reporter-dashboard"] = "dashboard reporter",
        [SuggestTests] = "test suggestions",
        [TypeScriptChecker] = "TypeScript checker",
    };

    private readonly string _directory = Path.Combine(directory, "components");

    /// <summary>The components of the running tool.</summary>
    public static InstalledComponents Current { get; } = new(AppContext.BaseDirectory);

    /// <summary>Every part that can be left out.</summary>
    public static IReadOnlyCollection<string> All => s_names.Keys;

    /// <summary>The component that mutates a project (.csproj, .fsproj, package.json, ...).</summary>
    public static string ForProject(string project) =>
        JavaScriptLanguageModule.IsProject(project) ? "js"
        : RustLanguageModule.IsProject(project) ? "rust"
        : GoLanguageModule.IsProject(project) ? "go"
        : PythonLanguageModule.IsProject(project) ? "python"
        : JavaLanguageModule.IsProject(project) ? "java"
        : PhpLanguageModule.IsProject(project) ? "php"
        : CppLanguageModule.IsProject(project) ? "cpp"
        : FSharpLanguageModule.IsProject(project) ? "fsharp"
        : "csharp";

    /// <summary>True for a project file of a language the tool mutates.</summary>
    public static bool IsProject(string file) =>
        file.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) || ForProject(file) != "csharp";

    /// <summary>The component behind a <c>--language</c> value; null for a value no component has.</summary>
    public static string? ForLanguage(string? language) => language?.ToLowerInvariant() switch
    {
        null or "csharp" or "cs" or "c#" => "csharp",
        "fsharp" or "fs" or "f#" => "fsharp",
        "javascript" or "js" or "typescript" or "ts" => "js",
        "rust" or "rs" => "rust",
        "go" or "golang" => "go",
        "python" or "py" => "python",
        "java" => "java",
        "cpp" or "c++" or "cxx" or "c" => "cpp",
        "assembly" or "asm" or "nasm" => "cpp",
        "php" => "php",
        "wasm" or "webassembly" => "wasm",
        "native" => "native",
        "llvm" => "llvm",
        _ => null,
    };

    /// <summary>The component behind a <c>--test-runner</c> value.</summary>
    public static string ForJavaScriptRunner(string runner) =>
        runner is "mocha" or "jasmine" or "cucumber" ? $"js-framework-{runner}" : $"js-runner-{runner}";

    /// <summary>The message for a component that was left out of the install, or null when it is there.</summary>
    public string? MissingMessage(string component)
    {
        string core = Path.Combine(_directory, "core");
        if (!File.Exists(core) || File.Exists(Path.Combine(_directory, component)))
        {
            return null;
        }

        string hint = File.ReadAllText(core).Trim().Replace("{0}", component, StringComparison.Ordinal);
        return $"This install of mutate.net has no {s_names.GetValueOrDefault(component, component)} (component '{component}'). {hint}".TrimEnd();
    }

    /// <summary>
    /// The message for a reporter that was left out, or null when all are there. The JSON report is always there: the
    /// <c>report</c> command and the result cache read it.
    /// </summary>
    public string? MissingReporterMessage(IEnumerable<string> reporters) =>
        reporters.Where(r => r != "json").Select(r => MissingMessage($"reporter-{r}")).FirstOrDefault(m => m is not null);

    /// <summary>The reporters of a run that names none: JSON, and HTML when it is installed.</summary>
    public string[] DefaultReporters => MissingMessage("reporter-html") is null ? ["json", "html"] : ["json"];

    /// <summary>
    /// The message for the test platform or a test framework that a built .NET test project uses and this install has
    /// not, or null when it has them all.
    /// </summary>
    public string? MissingForTests(string testApplication)
    {
        string platform = VsTestHost.IsVsTestProject(testApplication) ? "dotnet-runner-vstest" : "dotnet-runner-mtp";
        string? missing = FrameworksOf(testApplication).Prepend(platform).Select(MissingMessage).FirstOrDefault(m => m is not null);
        return missing is null ? null : $"{Path.GetFileName(testApplication)}: {missing}";
    }

    /// <summary>The components of the test frameworks that a built test assembly references.</summary>
    internal static IReadOnlyList<string> FrameworksOf(string testAssembly)
    {
        try
        {
            using var image = new PEReader(File.OpenRead(testAssembly));
            MetadataReader metadata = image.GetMetadataReader();
            string[] references = [.. metadata.AssemblyReferences.Select(r => metadata.GetString(metadata.GetAssemblyReference(r).Name))];
            return [.. s_testFrameworks
                .Where(f => references.Any(r => r.StartsWith(f.Assembly, StringComparison.OrdinalIgnoreCase)))
                .Select(f => f.Component)
                .Distinct(StringComparer.Ordinal)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or BadImageFormatException or InvalidOperationException)
        {
            return []; // the run itself says what is wrong with the assembly
        }
    }
}
