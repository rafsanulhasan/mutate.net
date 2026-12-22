using MutateNet.Cli;

namespace MutateNet.CSharp.Tests;

public sealed class InstalledComponentsTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("mutate-components-").FullName;

    [Fact]
    public void An_install_without_a_components_folder_has_everything()
    {
        Assert.Null(new InstalledComponents(_directory).MissingMessage("fsharp"));
    }

    [Fact]
    public void A_component_that_was_left_out_is_named_with_how_to_add_it()
    {
        Install("core", "Add it: sudo apt install mutate-net-{0}\n");
        Install("js", "");
        var components = new InstalledComponents(_directory);

        Assert.Null(components.MissingMessage("js"));
        Assert.Equal(
            "This install of mutate.net has no F# support (component 'fsharp'). Add it: sudo apt install mutate-net-fsharp",
            components.MissingMessage("fsharp"));
    }

    [Theory]
    [InlineData("App.csproj", "csharp")]
    [InlineData("App.fsproj", "fsharp")]
    [InlineData("package.json", "js")]
    [InlineData("Cargo.toml", "rust")]
    [InlineData("go.mod", "go")]
    [InlineData("pyproject.toml", "python")]
    public void A_project_file_decides_the_component(string file, string component)
    {
        Assert.Equal(component, InstalledComponents.ForProject(Path.Combine(_directory, file)));
    }

    [Theory]
    [InlineData(null, "csharp")]
    [InlineData("F#", "fsharp")]
    [InlineData("typescript", "js")]
    [InlineData("golang", "go")]
    [InlineData("cobol", null)]
    public void A_language_name_decides_the_component(string? language, string? component)
    {
        Assert.Equal(component, InstalledComponents.ForLanguage(language));
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private void Install(string component, string content)
    {
        string folder = Directory.CreateDirectory(Path.Combine(_directory, "components")).FullName;
        File.WriteAllText(Path.Combine(folder, component), content);
    }
}
