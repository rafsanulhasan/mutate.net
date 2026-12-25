using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using MutateNet.Core;
using MutateNet.CSharp.Loading;
using Shouldly;

namespace MutateNet.CSharp.Tests;

/// <summary>What needs no MSBuild load.</summary>
public sealed class LoadedProjectTests
{
    [Theory]
    [InlineData("Shop", "Shop")]
    [InlineData("Shop(net11.0)", "Shop")]
    [InlineData("Shop(old)(net10.0)", "Shop(old)")]
    [InlineData("Shop(beta)", "Shop(beta)")]
    [InlineData("Shop(net11.0", "Shop(net11.0")]
    [InlineData("Shop net11.0)", "Shop net11.0)")]
    [InlineData("(net11.0)", "(net11.0)")]
    [InlineData("S(net11.0-browser)", "S")]
    [InlineData("Shop(net11.0) more", "Shop(net11.0) more")]
    public void The_name_leaves_out_only_a_target_framework(string workspaceName, string name)
    {
        using var workspace = new AdhocWorkspace();
        ProjectLoader.NameOf(workspace.AddProject(workspaceName, LanguageNames.CSharp)).ShouldBe(name);
    }

    [Fact]
    public void One_target_framework_means_no_list_of_them() =>
        new LoadedProject("App", "App.csproj", "App", null, CSharpCompilation.Create("App"), []).TargetFrameworks.ShouldBeEmpty();

    [Fact]
    public async Task Which_framework_to_load_must_be_given()
    {
        ArgumentNullException refused = await Should.ThrowAsync<ArgumentNullException>(() =>
            ProjectLoader.LoadAsync("missing.csproj", null, useCache: false, session: null, selection: null!, TestContext.Current.CancellationToken));
        refused.ParamName.ShouldBe("selection");
    }
}
