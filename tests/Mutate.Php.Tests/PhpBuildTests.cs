using System.Text.Json;
using MutateNet.Core;
using MutateNet.Testing;
using MutateNet.Tree;

namespace MutateNet.Php.Tests;

/// <summary><see cref="PhpLanguageModule"/> with a fake engine and a fake PHP.</summary>
public sealed class PhpBuildTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-php-build-").FullName;
    private readonly FakeCommand _core = new(new FakeAnswer { Output = Json() });
    private readonly FakeCommand _php = new(new FakeAnswer { Output = "[]" });

    private string Project => Path.Combine(_root, "shop");

    private string Manifest => Path.Combine(Project, "composer.json");

    private string Sandbox => Path.Combine(_root, "out", "php", "src");

    private string Runtime => Path.Combine(_root, "out", "php", "runtime");

    public PhpBuildTests()
    {
        Directory.CreateDirectory(Path.Combine(Project, "src"));
        Directory.CreateDirectory(Path.Combine(Project, "vendor", "phpunit", "phpunit"));
        File.WriteAllText(Path.Combine(Project, "vendor", "autoload.php"), "<?php");
        File.WriteAllText(Path.Combine(Project, "src", "a.php"), "<?php\n1 + 2;\n");
        File.WriteAllText(Manifest, """{ "name": "my/shop", "autoload": { "psr-4": { "S\\": "src/" } } }""");
    }

    public void Dispose()
    {
        _core.Dispose();
        _php.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private static string Json(string[]? errors = null, int[]? placed = null) => JsonSerializer.Serialize(new
    {
        mutants = new[] { 1, 2 }.Select(id => new
        {
            id,
            key = new string('a', 31) + id,
            mutatorId = "arith.plus-to-minus",
            description = "+ to -",
            filePath = "src/a.php",
            location = new { startLine = 2, startColumn = 1, endLine = 2, endColumn = 6, spanStart = 6, spanLength = 5 },
            originalText = "1 + 2",
            replacementText = "1 - 2",
            @static = false,
        }),
        errors = errors ?? [],
        warnings = new[] { "passed over" },
        placed = (placed ?? [1, 2]).Length == 0 ? new Dictionary<string, int[][]>() : new() { ["src/a.php"] = [.. (placed ?? [1, 2]).Select(id => new[] { id, (8 * id) - 2, (8 * id) + 1, (8 * id) - 2, (8 * id) + 1, 0, 20 })] },
    });

    private Task<MutationBuildResult> BuildAsync(PhpLanguageModule? module = null, string? project = null, MutationFilter? filter = null) =>
        (module ?? Create()).BuildAsync(new MutationBuildRequest(project ?? Manifest, Path.Combine(_root, "out"), filter ?? MutationFilter.All), TestContext.Current.CancellationToken);

    private PhpLanguageModule Create() => new(new PhpEngine(new TreeEngine(_core.FilePath), _php.FilePath));

    [Theory]
    [InlineData("composer.json")]
    [InlineData("")]
    public async Task Mutants_go_into_a_copy_that_php_can_parse(string project)
    {
        foreach (string folder in (string[])["node_modules", ".idea", ".vscode", ".phpunit.cache", "kept"])
        {
            Directory.CreateDirectory(Path.Combine(Project, folder));
        }

        Directory.CreateDirectory(Path.Combine(Sandbox, "old"));
        PhpLanguageModule module = Create();
        (module.SandboxDirectory, module.RuntimeDirectory, module.AutoloadFile, module.Language).ShouldBe((null, null, "vendor/autoload.php", "php"));

        MutationBuildResult result = await new CallersContext().CheckAsync(() => BuildAsync(module, Path.Combine(Project, project), new MutationFilter { ExcludeFiles = ["x.php"] }));

        Assert.Multiple(
            () => result.Errors.ShouldBeEmpty(),
            () => (result.ProjectName, result.ProjectPath, result.Language, result.ArtifactPath).ShouldBe(("my/shop", Manifest, "php", Sandbox)),
            () => result.Mutants.Select(m => m.Id).ShouldBe([1, 2]),
            () => result.Warnings.ShouldBe(["passed over"]),
            () => result.Timings.Phases.Select(p => p.Key).ShouldBe(["copy", "analyze", "compile"]),
            () => (module.SandboxDirectory, module.RuntimeDirectory, module.AutoloadFile).ShouldBe((Sandbox, Runtime, "vendor/autoload.php")),
            () => Directory.GetDirectories(Sandbox).Select(d => Path.GetFileName(d)).Order(StringComparer.Ordinal).ShouldBe(["kept", "src", "vendor"]),
            () => Directory.GetFiles(Runtime, "*.php").Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal).ShouldBe(["mutate_check.php", "mutate_phpunit.php", "mutate_runtime.php"]),
            () => File.ReadAllText(Path.Combine(Runtime, "ini", "mutate.ini")).ShouldBe($"auto_prepend_file=\"{Path.Combine(Runtime, "mutate_runtime.php")}\"\nmemory_limit=-1\npcov.enabled=0\n"),
            () => _core.Calls.ShouldHaveSingleItem().Arguments.ShouldBe(["instrument", "--language", "php", "--root", Project, "--out", Sandbox, "--source", "src", "--mutate", "!x.php", "--skip", ""]));
        FakeCall check = _php.Calls.ShouldHaveSingleItem();
        Assert.Multiple(
            () => check.Arguments.ShouldBe([Path.Combine(Runtime, "mutate_check.php"), Path.Combine(Runtime, "files.txt")]),
            () => File.ReadAllLines(Path.Combine(Runtime, "files.txt")).ShouldBe(["src/a.php"]),
            () => check.Variables["PHP_INI_SCAN_DIR"].ShouldEndWith(Path.Combine(Runtime, "ini"), Case.Sensitive),
            () => check.Directory.ShouldEndWith(Path.Combine("php", "src"), Case.Sensitive));
    }

    [Fact]
    public async Task A_mutant_that_does_not_parse_is_left_out()
    {
        File.WriteAllText(Path.Combine(Project, "src", "a.php"), "<?php\n1 + 2;\n3 + 4;\n");
        _core.Answer(new FakeAnswer { Output = Json(), Times = 1 }, new FakeAnswer { Output = Json(placed: [2]) });
        _php.Answer(new FakeAnswer { Output = """[{"file":"src/a.php","line":2,"message":"unexpected token"}]""", Times = 1 }, new FakeAnswer { Output = "[]" });

        MutationBuildResult result = await BuildAsync();

        Assert.Multiple(
            () => result.Errors.ShouldBeEmpty(),
            () => result.Mutants.Select(m => (m.Status, m.StatusReason)).ShouldBe([(MutantStatus.CompileError, "unexpected token"), (MutantStatus.Pending, null)]),
            () => _core.Calls[1].Arguments[^1].ShouldBe("1"));
    }

    [Fact]
    public async Task A_parser_that_does_not_run_fails_the_build()
    {
        _php.Answer(new FakeAnswer { ExitCode = 255, Error = "no ", Output = "luck" });

        (await BuildAsync()).Errors.ShouldBe(["The mutated project does not compile, and the errors are not in a mutant:", "no luck"]);
    }

    [Fact]
    public async Task Without_mutants_there_is_nothing_to_parse()
    {
        _core.Answer(new FakeAnswer { Output = Json(placed: []) });

        (await BuildAsync()).Errors.ShouldBeEmpty();
        _php.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task Another_vendor_folder_and_no_name()
    {
        File.WriteAllText(Manifest, """{ "config": { "vendor-dir": "lib" } }""");
        Directory.Move(Path.Combine(Project, "vendor"), Path.Combine(Project, "lib"));
        PhpLanguageModule module = Create();

        MutationBuildResult result = await BuildAsync(module);

        Assert.Multiple(
            () => result.ProjectName.ShouldBe("shop"),
            () => module.AutoloadFile.ShouldBe("lib/autoload.php"));
    }

    [Fact]
    public async Task A_project_that_cannot_run_says_why()
    {
        string vendor = Path.Combine(Project, "vendor");
        Directory.CreateDirectory(Path.Combine(vendor, "pestphp"));
        await FailsAsync("This project uses Pest, which mutate.net does not run yet; it runs PHPUnit 9 and later.");
        Directory.Delete(vendor, recursive: true);
        Directory.CreateDirectory(vendor);
        await FailsAsync($"{Path.Combine(vendor, "autoload.php")} does not exist. Run 'composer install' first.");
        File.WriteAllText(Path.Combine(vendor, "autoload.php"), "<?php");
        const string missing = "PHPUnit is not installed in this project. Add it with 'composer require --dev phpunit/phpunit'.";
        await FailsAsync(missing);
        Directory.CreateDirectory(Path.Combine(vendor, "phpunit", "php-code-coverage"));
        await FailsAsync(missing);
        File.WriteAllText(Manifest, "{");
        MutationBuildResult broken = await BuildAsync();
        Assert.Multiple(
            () => broken.Errors.ShouldHaveSingleItem().ShouldStartWith(Manifest + ": ", Case.Sensitive),
            () => _core.Calls.ShouldBeEmpty());

        async Task FailsAsync(string error)
        {
            MutationBuildResult result = await BuildAsync();
            Assert.Multiple(
                () => result.Errors.ShouldBe([error]),
                () => (result.ProjectName, result.ProjectPath, result.Language).ShouldBe(("shop", Manifest, "php")),
                () => result.Timings.Phases.ShouldBeEmpty());
        }
    }

    [Fact]
    public async Task What_stops_the_engine_fails_the_build()
    {
        PhpLanguageModule module = Create();
        _core.Answer(new FakeAnswer { Output = Json(errors: ["cannot read a.php"]) });
        (await BuildAsync(module)).Errors.ShouldBe(["cannot read a.php"]);

        _core.Answer(new FakeAnswer { ExitCode = 1, Error = "broken" });
        MutationBuildResult result = await BuildAsync(module);

        Assert.Multiple(
            () => result.Errors.ShouldBe(["mutate-tree-core failed: broken"]),
            () => result.Timings.Phases.Select(p => p.Key).ShouldBe(["copy"]),
            () => module.SandboxDirectory.ShouldBeNull());
    }

    [Fact]
    public void Projects_mutators_and_arguments()
    {
        Assert.Multiple(
            () => PhpLanguageModule.IsProject(Path.Combine("x", "Composer.JSON")).ShouldBeTrue(),
            () => PhpLanguageModule.IsProject("package.json").ShouldBeFalse());
        _core.Answer(new FakeAnswer { Output = "arith.plus-to-minus\t+ to -\n" });
        PhpLanguageModule module = Create();
        Assert.Multiple(
            () => module.Mutators.Select(m => m.Id).ShouldBe(["arith.plus-to-minus"]),
            () => module.Mutators.ShouldBeSameAs(module.Mutators),
            () => _core.Calls.ShouldHaveSingleItem().Arguments[^1].ShouldBe("php"));
    }

    [Fact]
    public async Task A_request_is_required() =>
        (await Should.ThrowAsync<ArgumentNullException>(() => Create().BuildAsync(null!, TestContext.Current.CancellationToken))).ParamName.ShouldBe("request");
}
