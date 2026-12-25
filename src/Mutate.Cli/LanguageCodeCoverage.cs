using System.ComponentModel;
using System.Text.Json;
using System.Text.RegularExpressions;
using MutateNet.Core;
using MutateNet.Cpp;
using MutateNet.Go;
using MutateNet.Java;
using MutateNet.JavaScript;
using MutateNet.Php;
using MutateNet.Python;
using MutateNet.Rust;

namespace MutateNet.Cli;

/// <summary>What to measure for a project that is not a .NET one.</summary>
/// <param name="Module">The module that builds it.</param>
/// <param name="Project">Its project file.</param>
/// <param name="Filter">Which files take part.</param>
/// <param name="TestFilter">Which tests run; null for all.</param>
/// <param name="OutputDirectory">The run's output folder.</param>
/// <param name="Built">Completes when the module has built the project with its mutants.</param>
/// <param name="JavaScript">How a JavaScript project's tests run.</param>
internal sealed record LanguageCoverageRequest(
    ILanguageModule Module, string Project, MutationFilter Filter, TestFilter? TestFilter, string OutputDirectory, Task Built, JavaScriptTestRunnerOptions? JavaScript);

/// <summary>Measures code coverage in the languages besides C# and F#, each with the tools of its own world.</summary>
internal static partial class LanguageCodeCoverage
{
    private const int LongestReason = 300;

    /// <summary>The coverage of a project. What goes wrong is said in the report; it does not stop the run.</summary>
    public static async Task<CodeCoverage> MeasureAsync(LanguageCoverageRequest request, CancellationToken cancellationToken)
    {
        (ILanguageModule module, string project, MutationFilter filter, TestFilter? tests, string output, Task built, JavaScriptTestRunnerOptions? javaScript) = request;
        string work = Path.Combine(output, CodeCoverageRun.FolderName);
        try
        {
            switch (module)
            {
                case JavaScriptLanguageModule:
                    return await JavaScriptCodeCoverage.MeasureAsync(javaScript!, work, cancellationToken).ConfigureAwait(false);
                case RustLanguageModule rust:
                    return await RustCodeCoverage.MeasureAsync(rust.Engine, project, filter, work, Path.Combine(output, "rust", "coverage-target"), cancellationToken).ConfigureAwait(false);
                case GoLanguageModule go:
                    return await GoCodeCoverage.MeasureAsync(go.Engine, project, filter, work, cancellationToken).ConfigureAwait(false);
                case PythonLanguageModule python:
                    return await PythonCodeCoverage.MeasureAsync(python.Engine, project, filter, work, cancellationToken).ConfigureAwait(false);
                case PhpLanguageModule php:
                    return await PhpCodeCoverage.MeasureAsync(php.Engine, project, filter, tests, work, cancellationToken).ConfigureAwait(false);
                case CppLanguageModule cpp:
                    // Its build uses what the first one fetched.
                    await cpp.Configured.WaitAsync(cancellationToken).ConfigureAwait(false);
                    return await CppCodeCoverage.MeasureAsync(cpp, project, filter, tests, output, cancellationToken).ConfigureAwait(false);
                case JavaLanguageModule java:
                    // JaCoCo reads the classes of the build.
                    await built.WaitAsync(cancellationToken).ConfigureAwait(false);
                    return await JavaCodeCoverage.MeasureAsync(java.Engine, java.CoverageSetup!, java.Tests!, filter, tests, work, Path.Combine(output, "java", "coverage-tools"), cancellationToken).ConfigureAwait(false);
                default:
                    return CodeCoverage.NotMeasured("Coverage is measured on source code, not on compiled code.");
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or JsonException or Win32Exception)
        {
            string reason = Space().Replace(ex.Message.Trim(), " ");
            return CodeCoverage.NotMeasured($"Measuring the coverage failed: {(reason.Length > LongestReason ? reason[..LongestReason] + "..." : reason)}");
        }
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Space();
}
