using MutateNet.Core;
using MutateNet.Cpp;
using MutateNet.Go;
using MutateNet.Java;
using MutateNet.JavaScript;
using MutateNet.Php;
using MutateNet.Python;
using MutateNet.Rust;
using MutateNet.Tree;

namespace MutateNet.Cli.Tests.Reuse;

/// <summary>
/// For a language other than C# and F#: after each kind of change, a run that reuses verdicts gives the verdicts of a run that
/// tests every mutant. The project has one sum and one test, which is strict at first and lenient after the change.
/// </summary>
public abstract class LanguageReuseTests(ITestOutputHelper log)
{
    /// <summary>Throws when a tool that the language needs is missing.</summary>
    private protected abstract void Locate();

    private protected abstract string Project { get; }

    private protected abstract void Write(ReuseSandbox sandbox);

    private protected abstract IReadOnlyList<(string What, Action<ReuseSandbox> Edit)> Changes { get; }

    private protected virtual string[] Options => [];

    private protected virtual Task PrepareAsync(ReuseSandbox sandbox) => Task.CompletedTask;

    [Fact]
    public async Task A_run_that_reuses_verdicts_agrees_with_a_forced_one()
    {
        try
        {
            Locate();
        }
        catch (InvalidOperationException ex)
        {
            Assert.Skip(ex.Message);
        }

        using var sandbox = new ReuseSandbox();
        Directory.CreateDirectory(sandbox.Path(".git"));
        Write(sandbox);
        await PrepareAsync(sandbox);
        string[] arguments = ["--project", "{root}/" + Project, .. Options];
        Verdicts before = await sandbox.RunAsync(arguments);
        before.All.ShouldNotBeEmpty();
        // On a busy machine a mutant can time out instead, as in Verdicts.Statuses.
        before.All.ShouldAllBe(v => (v.Status == "Killed" || v.Status == "Timeout") && !v.Reused);

        using (ReuseSandbox copy = sandbox.Copy())
        {
            Verdicts again = await copy.RunAsync(arguments);
            again.Statuses.ShouldBe(before.Statuses);
            again.All.ShouldAllBe(v => v.Reused);
        }

        foreach ((string what, Action<ReuseSandbox> edit) in Changes)
        {
            log.WriteLine(what);
            Verdicts reusing = await sandbox.CompareAsync(before, edit, arguments);
            reusing.All.ShouldContain(v => v.Status == "Survived", what);
        }
    }
}

public sealed class JavaScriptReuseTests(ITestOutputHelper log) : LanguageReuseTests(log)
{
    private protected override void Locate() => NodeEngine.Locate(null);

    private protected override string Project => "shop/package.json";

    private protected override string[] Options => ["--mutate", "src/**"];

    private protected override void Write(ReuseSandbox sandbox)
    {
        sandbox.Write("shop/package.json", """{ "name": "shop", "type": "module", "scripts": { "test": "node --test" }, "dependencies": { "rates": "*" }, "lenient": false }""");
        sandbox.Write("shop/node_modules/rates/package.json", """{ "name": "rates", "version": "1.0.0", "type": "module", "main": "index.js" }""");
        sandbox.Write("shop/node_modules/rates/index.js", "export const strict = true;\n");
        sandbox.Write("shop/src/sums.js", "export const add = (a, b) => a + b;\n");
        sandbox.Write("shop/shared/rules.js", "export const strict = true;\n");
        sandbox.Write("shop/support/farther.js", "export const strict = () => true;\n");
        sandbox.Write("shop/support/helper.js", """
            import { readFileSync } from "node:fs";
            import * as farther from "./farther.js";
            import * as shared from "../shared/rules.js";
            import * as rates from "rates";

            const settings = JSON.parse(readFileSync(new URL("../package.json", import.meta.url)));
            const data = readFileSync(new URL("./data.txt", import.meta.url), "utf8");
            export const strict = () => farther.strict() && shared.strict && rates.strict && !settings.lenient && data === "strict";
            """);
        sandbox.Write("shop/support/data.txt", "strict");
        sandbox.Write("shop/test/sums.test.js", """
            import test from "node:test";
            import assert from "node:assert";
            import { add } from "../src/sums.js";
            import { strict } from "../support/helper.js";

            test("adds", () => {
                const sum = add(2, 3);
                assert.ok(!strict() || sum === 5);
            });
            """);
    }

    private protected override IReadOnlyList<(string, Action<ReuseSandbox>)> Changes =>
    [
        ("a helper", s => s.Replace("shop/support/helper.js", "=> farther", "=> false && farther")),
        ("a helper's helper", s => s.Replace("shop/support/farther.js", "true", "false")),
        ("a shared file", s => s.Replace("shop/shared/rules.js", "true", "false")),
        ("a data file", s => s.Write("shop/support/data.txt", "lenient")),
        ("a setting", s => s.Replace("shop/package.json", "\"lenient\": false", "\"lenient\": true")),
        ("a package", s =>
        {
            s.Replace("shop/node_modules/rates/package.json", "1.0.0", "2.0.0");
            s.Replace("shop/node_modules/rates/index.js", "true", "false");
        }),
    ];
}

public sealed class PythonReuseTests(ITestOutputHelper log) : LanguageReuseTests(log)
{
    private protected override void Locate() => PythonEngine.Locate(Environment.CurrentDirectory);

    private protected override string Project => "shop/pyproject.toml";

    private protected override void Write(ReuseSandbox sandbox)
    {
        sandbox.Write("shop/pyproject.toml", """
            [project]
            name = "shop"
            version = "1.0"

            [tool.pytest.ini_options]
            pythonpath = [".", "tests", "tests/shared"]
            testpaths = ["tests"]
            markers = ["strict"]
            """);
        sandbox.Write("shop/shop/__init__.py", "");
        sandbox.Write("shop/shop/sums.py", "def add(a, b):\n    return a + b\n");
        sandbox.Write("shop/tests/shared/shared_rules.py", "STRICT = True\n");
        sandbox.Write("shop/tests/farther.py", "def strict():\n    return True\n");
        sandbox.Write("shop/tests/helper.py", "import farther\nimport shared_rules\n\n\ndef strict():\n    return farther.strict() and shared_rules.STRICT\n");
        sandbox.Write("shop/tests/data.txt", "strict");
        sandbox.Write("shop/tests/conftest.py", "import pytest\n\n\n@pytest.fixture\ndef prepared():\n    return True\n");
        sandbox.Write("shop/tests/test_sums.py", """
            from pathlib import Path

            from helper import strict
            from shop.sums import add


            def test_adds(prepared, pytestconfig):
                data = (Path(__file__).parent / "data.txt").read_text()
                total = add(2, 3)
                if strict() and prepared and data == "strict" and "lenient" not in pytestconfig.getini("markers"):
                    assert total == 5

            """);
    }

    private protected override IReadOnlyList<(string, Action<ReuseSandbox>)> Changes =>
    [
        ("a helper", s => s.Replace("shop/tests/helper.py", "return farther", "return False and farther")),
        ("a helper's helper", s => s.Replace("shop/tests/farther.py", "True", "False")),
        ("a shared file", s => s.Replace("shop/tests/shared/shared_rules.py", "True", "False")),
        ("a fixture", s => s.Replace("shop/tests/conftest.py", "True", "False")),
        ("a data file", s => s.Write("shop/tests/data.txt", "lenient")),
        ("a setting", s => s.Replace("shop/pyproject.toml", "[\"strict\"]", "[\"lenient\"]")),
    ];
}

public sealed class GoReuseTests(ITestOutputHelper log) : LanguageReuseTests(log)
{
    private protected override void Locate() => GoEngine.Locate();

    private protected override string Project => "shop/go.mod";

    private protected override void Write(ReuseSandbox sandbox)
    {
        sandbox.Write("shop/go.mod", "module example.com/shop\n\ngo 1.22\n\nrequire example.com/rates v1.0.0\n\nreplace example.com/rates => ../rates\n");
        sandbox.Write("rates/go.mod", "module example.com/rates\n\ngo 1.22\n");
        sandbox.Write("rates/rates.go", "package rates\n\nfunc Strict() bool { return true }\n");
        sandbox.Write("rates2/go.mod", "module example.com/rates\n\ngo 1.22\n");
        sandbox.Write("rates2/rates.go", "package rates\n\nfunc Strict() bool { return false }\n");
        sandbox.Write("shop/sums.go", "package shop\n\nfunc Add(a, b int) int {\n\treturn a + b\n}\n");
        sandbox.Write("shop/helper_test.go", "package shop\n\nimport \"example.com/rates\"\n\nfunc strict() bool { return farther() && rates.Strict() }\n");
        sandbox.Write("shop/farther_test.go", "package shop\n\nfunc farther() bool { return true }\n");
        sandbox.Write("shop/testdata/data.txt", "strict");
        sandbox.Write("shop/sums_test.go", """
            package shop

            import (
            	"os"
            	"testing"
            )

            func TestAdds(t *testing.T) {
            	data, _ := os.ReadFile("testdata/data.txt")
            	sum := Add(2, 3)
            	if strict() && string(data) == "strict" && sum != 5 {
            		t.Fatal(sum)
            	}
            }

            """);
    }

    private protected override IReadOnlyList<(string, Action<ReuseSandbox>)> Changes =>
    [
        ("a helper", s => s.Replace("shop/helper_test.go", "return farther", "return false && farther")),
        ("a helper's helper", s => s.Replace("shop/farther_test.go", "true", "false")),
        ("a module outside the project", s => s.Replace("rates/rates.go", "true", "false")),
        ("the module that is used", s => s.Replace("shop/go.mod", "../rates", "../rates2")),
        ("a data file", s => s.Write("shop/testdata/data.txt", "lenient")),
    ];
}

public sealed class RustReuseTests(ITestOutputHelper log) : LanguageReuseTests(log)
{
    private protected override void Locate() => RustEngine.Locate();

    private protected override string Project => "shop/Cargo.toml";

    private protected override void Write(ReuseSandbox sandbox)
    {
        sandbox.Write("shop/Cargo.toml", """
            [package]
            name = "shop"
            version = "0.1.0"
            edition = "2021"

            [features]
            default = []
            lenient = []

            [dev-dependencies]
            rates = { path = "../rates" }
            """);
        sandbox.Write("rates/Cargo.toml", "[package]\nname = \"rates\"\nversion = \"1.0.0\"\nedition = \"2021\"\n");
        sandbox.Write("rates/src/lib.rs", "pub fn strict() -> bool { true }\n");
        sandbox.Write("shop/build.rs", """
            use std::{env, fs, path::Path};

            fn main() {
                println!("cargo:rerun-if-changed=rule.txt");
                let rule = fs::read_to_string("rule.txt").unwrap();
                fs::write(Path::new(&env::var("OUT_DIR").unwrap()).join("rule.rs"), format!("const GENERATED: bool = {};", rule.trim())).unwrap();
            }
            """);
        sandbox.Write("shop/rule.txt", "true");
        sandbox.Write("shop/src/lib.rs", "pub fn add(a: i32, b: i32) -> i32 {\n    a + b\n}\n");
        sandbox.Write("shop/tests/common/farther.rs", "pub fn strict() -> bool { true }\n");
        sandbox.Write("shop/tests/common/mod.rs", "mod farther;\n\npub fn strict() -> bool { farther::strict() && rates::strict() }\n");
        sandbox.Write("shop/tests/sums.rs", """
            mod common;

            include!(concat!(env!("OUT_DIR"), "/rule.rs"));

            #[test]
            fn adds() {
                let sum = shop::add(2, 3);
                if common::strict() && GENERATED && !cfg!(feature = "lenient") {
                    assert_eq!(5, sum);
                }
            }
            """);
    }

    private protected override IReadOnlyList<(string, Action<ReuseSandbox>)> Changes =>
    [
        ("a helper", s => s.Replace("shop/tests/common/mod.rs", "{ farther", "{ false && farther")),
        ("a helper's helper", s => s.Replace("shop/tests/common/farther.rs", "true", "false")),
        ("a package outside the project", s => s.Replace("rates/src/lib.rs", "true", "false")),
        ("generated code", s => s.Write("shop/rule.txt", "false")),
        ("a build setting", s => s.Replace("shop/Cargo.toml", "default = []", "default = [\"lenient\"]")),
    ];
}

public sealed class JavaReuseTests(ITestOutputHelper log) : LanguageReuseTests(log)
{
    private protected override void Locate()
    {
        JavaEngine.Locate();
        LanguageTools.Require("mvn");
    }

    private protected override string Project => "pom.xml";

    private protected override void Write(ReuseSandbox sandbox)
    {
        LanguageTools.CopyFixture(sandbox, "java-calculator/pom.xml", "pom.xml");
        sandbox.Write("src/main/java/shop/Sums.java", "package shop;\n\npublic final class Sums {\n    public static int add(int a, int b) {\n        return a + b;\n    }\n}\n");
        sandbox.Write("src/test/java/shop/Helper.java", "package shop;\n\nfinal class Helper {\n    static boolean strict() {\n        return Farther.strict();\n    }\n}\n");
        sandbox.Write("src/test/java/shop/Farther.java", "package shop;\n\nfinal class Farther {\n    static boolean strict() {\n        return true;\n    }\n}\n");
        sandbox.Write("src/test/resources/data.txt", "strict");
        sandbox.Write("src/test/java/shop/SumsTest.java", """
            package shop;

            import static org.junit.jupiter.api.Assertions.assertEquals;

            import org.junit.jupiter.api.Test;

            class SumsTest {
                @Test
                void adds() throws Exception {
                    String data = new String(SumsTest.class.getResourceAsStream("/data.txt").readAllBytes());
                    int sum = Sums.add(2, 3);
                    if (Helper.strict() && data.equals("strict")) {
                        assertEquals(5, sum);
                    }
                }
            }
            """);
    }

    private protected override IReadOnlyList<(string, Action<ReuseSandbox>)> Changes =>
    [
        ("a helper", s => s.Replace("src/test/java/shop/Helper.java", "Farther.strict()", "!Farther.strict()")),
        ("a helper's helper", s => s.Replace("src/test/java/shop/Farther.java", "true", "false")),
        ("a data file", s => s.Write("src/test/resources/data.txt", "lenient")),
    ];
}

public sealed class CReuseTests(ITestOutputHelper log) : LanguageReuseTests(log)
{
    private protected override void Locate() => CppEngine.Locate();

    private protected override string Project => "shop/CMakeLists.txt";

    private protected override void Write(ReuseSandbox sandbox)
    {
        sandbox.Write("shop/CMakeLists.txt", """
            cmake_minimum_required(VERSION 3.16)
            project(shop C)
            enable_testing()
            add_library(sums src/sums.c)
            target_include_directories(sums PUBLIC src)
            add_executable(sums_test tests/sums_test.c)
            target_link_libraries(sums_test sums)
            target_compile_definitions(sums_test PRIVATE LENIENT=0)
            add_test(NAME sums_test COMMAND sums_test)
            """);
        sandbox.Write("shop/src/sums.h", "int add(int a, int b);\n");
        sandbox.Write("shop/src/sums.c", "#include \"sums.h\"\n\nint add(int a, int b)\n{\n    return a + b;\n}\n");
        sandbox.Write("shop/tests/shared/rules.h", "static int shared(void) { return 1; }\n");
        sandbox.Write("shop/tests/farther.h", "static int farther(void) { return 1; }\n");
        sandbox.Write("shop/tests/helper.h", "#include \"farther.h\"\n#include \"shared/rules.h\"\n\nstatic int strict(void) { return farther() && shared() && !LENIENT; }\n");
        sandbox.Write("shop/tests/sums_test.c", "#include \"helper.h\"\n#include \"sums.h\"\n\nint main(void)\n{\n    int sum = add(2, 3);\n    return strict() && sum != 5 ? 1 : 0;\n}\n");
    }

    private protected override IReadOnlyList<(string, Action<ReuseSandbox>)> Changes =>
    [
        ("a helper", s => s.Replace("shop/tests/helper.h", "return farther()", "return 0 && farther()")),
        ("a helper's helper", s => s.Replace("shop/tests/farther.h", "return 1", "return 0")),
        ("a shared file", s => s.Replace("shop/tests/shared/rules.h", "return 1", "return 0")),
        ("a build setting", s => s.Replace("shop/CMakeLists.txt", "LENIENT=0", "LENIENT=1")),
    ];
}

public sealed class PhpReuseTests(ITestOutputHelper log) : LanguageReuseTests(log)
{
    private protected override void Locate()
    {
        PhpEngine.Locate();
        LanguageTools.Require("composer");
    }

    private protected override string Project => "composer.json";

    private protected override void Write(ReuseSandbox sandbox)
    {
        LanguageTools.CopyFixture(sandbox, "php-calculator/composer.json", "composer.json");
        LanguageTools.CopyFixture(sandbox, "php-calculator/phpunit.xml", "phpunit.xml");
        sandbox.Write("src/Sums.php", "<?php\n\nnamespace Calculator;\n\nfinal class Sums\n{\n    public static function add(int $a, int $b): int\n    {\n        return $a + $b;\n    }\n}\n");
        sandbox.Write("tests/farther.php", "<?php\n\nreturn true;\n");
        sandbox.Write("tests/helper.php", "<?php\n\nreturn require __DIR__ . '/farther.php';\n");
        sandbox.Write("tests/SumsTest.php", """
            <?php

            namespace Calculator\Tests;

            use Calculator\Sums;
            use PHPUnit\Framework\TestCase;

            final class SumsTest extends TestCase
            {
                public function testAdds(): void
                {
                    $sum = Sums::add(2, 3);
                    $strict = require __DIR__ . '/helper.php';
                    self::assertTrue(!$strict || $sum === 5);
                }
            }
            """);
    }

    private protected override Task PrepareAsync(ReuseSandbox sandbox) => LanguageTools.RunAsync("composer", ["install", "--quiet", "--no-interaction"], sandbox.Path("."));

    private protected override IReadOnlyList<(string, Action<ReuseSandbox>)> Changes =>
    [
        ("a helper", s => s.Replace("tests/helper.php", "return require", "return !require")),
        ("a helper's helper", s => s.Replace("tests/farther.php", "true", "false")),
    ];
}

internal static class LanguageTools
{
    public static void Require(string tool)
    {
        if (ToolPath.Find(tool, null, Environment.GetEnvironmentVariable) is null)
        {
            throw new InvalidOperationException($"{tool} was not found.");
        }
    }

    public static void CopyFixture(ReuseSandbox sandbox, string from, string to) =>
        sandbox.Write(to, File.ReadAllText(Path.Combine(SolutionSample.RepositoryRoot(), "tests", "fixtures", from)));

    public static async Task RunAsync(string tool, string[] arguments, string directory)
    {
        ProcessResult result = await ProcessRunner.RunAsync(
            ToolPath.Find(tool, null, Environment.GetEnvironmentVariable)!, arguments, directory, null, null, TestContext.Current.CancellationToken);
        Assert.SkipWhen(result.ExitCode != 0, $"{tool} failed: {result.Error}");
    }
}
