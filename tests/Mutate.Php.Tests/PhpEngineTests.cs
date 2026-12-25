using MutateNet.Tree;

namespace MutateNet.Php.Tests;

public sealed class PhpEngineTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-php-engine-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void The_variable_names_php()
    {
        string php = Path.Combine(_root, "my-php");
        File.WriteAllText(php, "");
        var core = new TreeEngine("core");

        PhpEngine engine = PhpEngine.Locate(() => core, name => name == "MUTATE_PHP" ? php : null);

        Assert.Same(core, engine.Core);
        Assert.Equal(php, engine.PhpPath);
    }

    [Fact]
    public void Without_php_the_message_says_what_to_do() =>
        Assert.Equal(
            "PHP was not found. Put php on the PATH, or set MUTATE_PHP.",
            Assert.Throws<InvalidOperationException>(() => PhpEngine.Locate(() => new TreeEngine("core"), _ => null)).Message);

    [Fact]
    public void Every_php_process_loads_the_switch_and_starts_without_a_mutant()
    {
        Dictionary<string, string?> environment = PhpEngine.ProcessEnvironment("runtime");

        Assert.Equal(Environment.GetEnvironmentVariable("PHP_INI_SCAN_DIR") + Path.PathSeparator + Path.Combine("runtime", "ini"), environment["PHP_INI_SCAN_DIR"]);
        Assert.Equal("off", environment["XDEBUG_MODE"]);
        Assert.Equal(["MUTATE_ACTIVE", "MUTATE_COVERAGE_DIR", "MUTATE_HIT_LIMIT", "MUTATE_MAIN"], environment.Where(v => v.Value is null).Select(v => v.Key).Order(StringComparer.Ordinal));
    }
}
