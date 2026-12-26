using MutateNet.Core;

namespace MutateNet.JavaScript.Tests;

public sealed class JavaScriptLanguageModuleTests
{
    private const string InstrumentOutput = """
        {
          "files": ["src/calc.ts"],
          "errors": ["src/broken.ts: Unexpected token (1:5)"],
          "mutants": [
            {
              "id": 1, "key": "ea799730c9f48a099a523fee7edebeed", "mutatorId": "arith.plus-to-minus",
              "description": "arith.plus-to-minus", "filePath": "src/calc.ts",
              "location": { "startLine": 2, "startColumn": 10, "endLine": 2, "endColumn": 15, "spanStart": 61, "spanLength": 5 },
              "originalText": "a + b", "replacementText": "a - b", "status": "Pending"
            },
            {
              "id": 2, "key": "00000000000000000000000000000002", "mutatorId": "string.to-empty",
              "description": "string.to-empty", "filePath": "src/calc.ts",
              "location": { "startLine": 7, "startColumn": 15, "endLine": 7, "endColumn": 33, "spanStart": 140, "spanLength": 18 },
              "originalText": "'Division by zero'", "replacementText": "\"\"", "status": "Ignored",
              "statusReason": "Disabled by a mutate-disable-next-line comment.", "static": true
            }
          ]
        }
        """;

    [Fact]
    public void The_engine_output_becomes_mutants_with_keys_locations_and_statuses()
    {
        (List<Mutant> mutants, List<string> errors) = JavaScriptLanguageModule.Parse(InstrumentOutput);

        Assert.Equal(["src/broken.ts: Unexpected token (1:5)"], errors);
        Assert.Equal(2, mutants.Count);
        Mutant plus = mutants[0];
        Assert.Equal(1, plus.Id);
        Assert.Equal(MutantKey.Parse("ea799730c9f48a099a523fee7edebeed"), plus.Key);
        Assert.Equal("arith.plus-to-minus", plus.MutatorId);
        Assert.Equal("src/calc.ts", plus.FilePath);
        Assert.Equal(new SourceLocation(2, 10, 2, 15, 61, 5), plus.Location);
        Assert.Equal(("a + b", "a - b"), (plus.OriginalText, plus.ReplacementText));
        Assert.Equal(MutantStatus.Pending, plus.Status);
        Assert.False(plus.RunsOncePerProcess);

        Assert.Equal(MutantStatus.Ignored, mutants[1].Status);
        Assert.Equal("Disabled by a mutate-disable-next-line comment.", mutants[1].StatusReason);
        Assert.True(mutants[1].RunsOncePerProcess);
    }

    [Fact]
    public void The_checker_output_becomes_a_summary()
    {
        const string json = """
            { "files": [], "errors": [], "mutants": [],
              "checker": { "name": "typescript", "version": "5.9.3", "checked": 46, "rejected": 7, "skipped": 2, "checks": 24, "files": 1, "durationMs": 1350, "checkMs": 900 } }
            """;

        TypeScriptCheck check = Assert.IsType<TypeScriptCheck>(JavaScriptLanguageModule.ParseCheck(json));

        Assert.Equal(new TypeScriptCheck("5.9.3", 46, 7, 2, 1, 24, TimeSpan.FromMilliseconds(1350)), check);
        Assert.Equal(
            "TypeScript checker (typescript 5.9.3): 7 of 46 mutants do not compile and are not tested; 24 checks in 1 files, 1350 ms; 2 mutants in JavaScript files not checked",
            check.Summary);
        Assert.Null(JavaScriptLanguageModule.ParseCheck(InstrumentOutput));
    }

    [Fact]
    public void The_checker_is_passed_to_the_engine_only_when_set()
    {
        Assert.Empty(new JavaScriptLanguageModule(new NodeEngine("node", "cli.mjs")).CheckerArguments());
        Assert.Equal(
            ["--checker", "typescript"],
            new JavaScriptLanguageModule(new NodeEngine("node", "cli.mjs")) { Checker = JavaScriptLanguageModule.TypeScriptChecker }.CheckerArguments());
    }

    [Theory]
    [InlineData("package.json", true)]
    [InlineData("web/PACKAGE.JSON", true)]
    [InlineData("src/Lib/Lib.csproj", false)]
    [InlineData("web", false)]
    public void A_package_json_marks_a_javascript_project(string path, bool expected) =>
        Assert.Equal(expected, JavaScriptLanguageModule.IsProject(path));

    [Fact]
    public void The_project_root_is_the_folder_of_the_package_json_or_the_folder_given()
    {
        string folder = Path.GetFullPath("web");
        Assert.Equal(folder, JavaScriptLanguageModule.ProjectRoot(Path.Combine("web", "package.json")));
        Assert.Equal(folder, JavaScriptLanguageModule.ProjectRoot("web"));
    }

    [Fact]
    public void Filters_become_engine_arguments_with_excluded_files_prefixed()
    {
        var filter = new MutationFilter { IncludeFiles = ["src/**/*.ts"], ExcludeFiles = ["src/gen/**"], ExcludeMutators = ["string.*"] };

        Assert.Equal(
            ["--root", "/p", "--mutate", "src/**/*.ts", "--mutate", "!src/gen/**", "--exclude-mutator", "string.*"],
            NodeEngine.FilterArguments("/p", filter));
    }
}
