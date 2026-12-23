using MutateNet.CSharp;
using MutateNet.CSharp.Il;
using MutateNet.CSharp.Loading;
using MutateNet.FSharp;

namespace MutateNet.Cli.Tests;

/// <summary>What the commands use when nothing is faked.</summary>
public sealed class CliHostTests
{
    private readonly CliHost _host = new();

    [Fact]
    public void The_dotnet_modules_get_the_runs_options()
    {
        using var session = new ProjectLoadSession();
        var options = new DotnetModuleOptions(new Dictionary<string, string> { ["A"] = "b" }, UseInputsCache: false, IlMutationMode.All, session);

        var csharp = Assert.IsType<CSharpLanguageModule>(_host.CSharp(options));
        Assert.Equal((options.Properties, false, IlMutationMode.All, session), (csharp.MSBuildProperties, csharp.UseInputsCache, csharp.IlMutation, csharp.Session));
        Assert.Same(options.Properties, Assert.IsType<FSharpLanguageModule>(_host.FSharp(options)).MSBuildProperties);
    }

    [Fact]
    public void An_upload_gives_up_after_a_minute()
    {
        using HttpClient client = _host.Http();

        Assert.Equal(TimeSpan.FromMinutes(1), client.Timeout);
    }

    [Fact]
    public void Suggestions_come_from_the_given_model()
    {
        using ITestSuggester suggester = _host.Suggester("a-model");

        Assert.Equal("a-model", suggester.Model);
    }
}
