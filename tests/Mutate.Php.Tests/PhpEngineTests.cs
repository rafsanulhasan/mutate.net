using MutateNet.Testing;
using MutateNet.Tree;

namespace MutateNet.Php.Tests;

public sealed class PhpEngineTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-php-engine-").FullName;

    public void Dispose() => TestFolder.Delete(_root);

    [Fact]
    public void The_variable_names_php()
    {
        string php = Path.Combine(_root, "my-php");
        File.WriteAllText(php, "");
        var core = new TreeEngine("core");

        PhpEngine engine = PhpEngine.Locate(() => core, name => name == "MUTATE_PHP" ? php : null);

        Assert.Multiple(
            () => engine.Core.ShouldBeSameAs(core),
            () => engine.PhpPath.ShouldBe(php));
    }

    [Fact]
    public void Php_is_found_on_the_path()
    {
        string php = Path.Combine(_root, OperatingSystem.IsWindows() ? "php.exe" : "php");
        File.WriteAllText(php, "");

        PhpEngine.Locate(() => new TreeEngine("core"), name => name == "PATH" ? _root : null).PhpPath.ShouldBe(php);
    }

    [Fact]
    public void Without_php_the_message_says_what_to_do() =>
        Should.Throw<InvalidOperationException>(() => PhpEngine.Locate(() => new TreeEngine("core"), _ => null)).Message.ShouldBe("PHP was not found. Put php on the PATH, or set MUTATE_PHP.");

    [Fact]
    public void Every_php_process_loads_the_switch_and_starts_without_a_mutant()
    {
        Dictionary<string, string?> environment = PhpEngine.ProcessEnvironment("runtime", name => $"my {name}");

        Assert.Multiple(
            // On top of PHP's own.
            () => PhpEngine.ProcessEnvironment("runtime").Keys.ShouldBe(environment.Keys),
            () => environment["PHP_INI_SCAN_DIR"].ShouldBe("my PHP_INI_SCAN_DIR" + Path.PathSeparator + Path.Combine("runtime", "ini")),
            () => environment["XDEBUG_MODE"].ShouldBe("off"),
            () => environment.Where(v => v.Value is null).Select(v => v.Key).Order(StringComparer.Ordinal).ShouldBe(["MUTATE_ACTIVE", "MUTATE_CONSTANT", "MUTATE_COVERAGE_DIR", "MUTATE_HIT_LIMIT", "MUTATE_LIMIT_OF_OTHERS", "MUTATE_MAIN"]));
    }
}
