using MutateNet.Cli;

namespace MutateNet.CSharp.Tests;

/// <summary>--test-runner and the options that configure a JavaScript test runner.</summary>
public sealed class TestRunnerOptionTests
{
    [Fact]
    public void The_options_parse()
    {
        CommandLine commandLine = CommandLine.Parse(["run", "--test-runner", "tap", "--test-files", "a/*.js", "--test-files", "b/*.js", "--test-node-args", "--import tsx", "--test-runner-config", "x.json", "--test-command", "npm run unit"]);

        Assert.Empty(commandLine.Errors);
        Assert.Equal(["a/*.js", "b/*.js"], commandLine.Values("--test-files"));
        Assert.Equal(["--import tsx"], commandLine.Values("--test-node-args"));
        Assert.Equal("x.json", commandLine.Value("--test-runner-config"));
        Assert.Equal("npm run unit", commandLine.Value("--test-command"));
    }

    [Fact]
    public async Task An_unknown_test_runner_is_a_usage_error_that_names_the_known_ones()
    {
        string project = Directory.CreateTempSubdirectory("mutate-runner-").FullName;
        try
        {
            await File.WriteAllTextAsync(Path.Combine(project, "package.json"), "{}", TestContext.Current.CancellationToken);
            using var output = new StringWriter();
            using var error = new StringWriter();

            int exit = await CliApp.RunAsync(["run", "--project", project, "--test-runner", "ava"], "dotnet mutate", output, error, TestContext.Current.CancellationToken);

            Assert.Equal(CliApp.UsageError, exit);
            Assert.Contains("Unknown test runner 'ava'. Use vitest, jest, mocha, jasmine, karma, cucumber, tap or command.", error.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(project, recursive: true);
        }
    }
}
