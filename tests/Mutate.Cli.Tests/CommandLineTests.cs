namespace MutateNet.Cli.Tests;

public sealed class CommandLineTests
{
    public static TheoryData<string, string> ValueOptions()
    {
        var data = new TheoryData<string, string>
        {
            { "-p", "--project" },
            { "-o", "--output" },
            { "-m", "--mutate" },
            { "-c", "--config" },
            { "-f", "--config" },
            { "--config-file", "--config" },
            { "-t", "--test-project" },
            { "--test-case-filter", "--test-filter" },
            { "-r", "--reporter" },
            { "-s", "--source" },
            { "-b", "--break-at" },
        };
        foreach (string option in (string[])
        [
            "--project", "--solution", "--project-filter", "--output", "--mutate", "--exclude-mutator", "--include-mutator",
            "--disable-equivalent-filter", "--mutator-profile", "--mutation-level", "--il", "--bytecode", "--property", "--config", "--test-project",
            "--concurrency", "--timeout-factor", "--timeout-ms", "--loop-detection", "--hit-limit-factor", "--max-mutants",
            "--confirm-runs", "--time-budget", "--test-stages", "--since", "--property-seed", "--test-filter", "--architecture-tests",
            "--incremental-file", "--reporter", "--language", "--test-runner", "--test-runner-config", "--test-command", "--test-files",
            "--test-node-args", "--js-engine", "--checker", "--python-coverage", "--source", "--target", "--base-path",
            "--threshold-high", "--threshold-low", "--break-at", "--dashboard-url", "--dashboard-project", "--dashboard-version",
            "--dashboard-module", "--dashboard-live-transport", "--format", "--report", "--file", "--mutant", "--max-suggestions", "--model",
        ])
        {
            data.Add(option, option);
        }

        return data;
    }

    public static TheoryData<string, string> Flags()
    {
        var data = new TheoryData<string, string> { { "-h", "--help" }, { "-?", "--help" }, { "-v", "--verbose" } };
        foreach (string flag in (string[])
        [
            "--help", "--version", "--force", "--no-cache", "--no-test", "--no-result-cache", "--ignore-static", "--confirm-kills",
            "--dashboard-live", "--no-dashboard-live", "--keep-work", "--keep-equivalent", "--incremental", "--no-incremental", "--verbose", "--timings", "--fail-on-survivors",
            "--ts-checker", "--dry-run",
        ])
        {
            data.Add(flag, flag);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(ValueOptions))]
    public async Task An_option_takes_the_next_argument_and_the_help_names_it(string written, string option)
    {
        CommandLine line = CommandLine.Parse([written, "a value"]);

        Assert.Empty(line.Errors);
        Assert.Equal("a value", line.Value(option));
        Assert.Equal(["a value"], line.Values(option));
        Assert.Matches($"(?m)(^|[ ,]){System.Text.RegularExpressions.Regex.Escape(written)}([ ,)]|$)", await HelpAsync());
    }

    [Theory]
    [MemberData(nameof(Flags))]
    public async Task A_flag_takes_no_value_and_the_help_names_it(string written, string flag)
    {
        CommandLine line = CommandLine.Parse([written, "next"]);

        Assert.Empty(line.Errors);
        Assert.True(line.Has(flag));
        Assert.Equal(["next"], line.Positionals);
        if (written != "-?")
        {
            Assert.Contains(written, await HelpAsync(), StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("run")]
    [InlineData("list-mutators")]
    [InlineData("init")]
    [InlineData("migrate")]
    [InlineData("report")]
    [InlineData("help")]
    public void The_first_argument_may_name_the_command(string command)
    {
        CommandLine line = CommandLine.Parse([command, "x", "--force"]);

        Assert.Equal(command, line.Command);
        Assert.Equal(["x"], line.Positionals);
        Assert.True(line.Has("--force"));
    }

    [Fact]
    public void Without_a_command_it_is_a_run()
    {
        Assert.Equal("run", CommandLine.Parse([]).Command);
        CommandLine line = CommandLine.Parse(["--force", "init"]);
        Assert.Equal("run", line.Command);
        Assert.Equal(["init"], line.Positionals);
    }

    [Fact]
    public void A_value_may_follow_an_equals_sign()
    {
        CommandLine line = CommandLine.Parse(["--property=A=b", "--output=", "--property", "C=d", "-p=x", "a=b", "--=c"]);

        Assert.Equal(["A=b", "C=d"], line.Values("--property"));
        Assert.Equal("C=d", line.Value("--property"));
        Assert.Equal("", line.Value("--output"));
        Assert.Equal(["a=b"], line.Positionals);
        Assert.Equal(["Unknown option -p=x.", "Unknown option --."], line.Errors);
    }

    [Fact]
    public void An_option_that_was_not_given_has_no_value()
    {
        CommandLine line = CommandLine.Parse(["--force"]);

        Assert.Null(line.Value("--project"));
        Assert.Empty(line.Values("--project"));
        Assert.False(line.Has("--no-test"));
    }

    [Fact]
    public void Every_mistake_is_reported()
    {
        CommandLine line = CommandLine.Parse(["--what", "-x", "--project"]);

        Assert.Equal(["Unknown option --what.", "Unknown option -x.", "Option --project needs a value."], line.Errors);
    }

    private static async Task<string> HelpAsync()
    {
        var output = new StringWriter();
        await CliApp.RunAsync(["help"], "mutate", output, TextWriter.Null, TestContext.Current.CancellationToken);
        return output.ToString();
    }

    [Fact]
    public void A_copy_differs_in_one_option_only()
    {
        CommandLine line = CommandLine.Parse(["init", "here", "--mutate", "a", "--format", "json"]);

        CommandLine other = line.With("--mutate", "b", "c");

        Assert.Multiple(
            () => (other.Command, other.Value("--format")).ShouldBe((line.Command, "json")),
            () => other.Positionals.ShouldBe(line.Positionals),
            () => other.Values("--mutate").ShouldBe(["b", "c"]),
            () => line.Values("--mutate").ShouldBe(["a"]),
            () => line.With("--mutate").Values("--mutate").ShouldBeEmpty());
    }
}
