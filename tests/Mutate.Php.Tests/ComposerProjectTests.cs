using MutateNet.Testing;

namespace MutateNet.Php.Tests;

public sealed class ComposerProjectTests
{
    [Fact]
    public void Production_code_is_what_autoload_names()
    {
        ComposerProject project = ComposerProject.Read("""
            {
                "name": "a/b",
                "config": { "vendor-dir": "lib/vendor/" },
                "autoload": { "psr-4": { "A\\": "src/", "B\\": ["b", "c/"] }, "classmap": ["d"], "files": ["e.php"], "exclude-from-classmap": ["x"] },
                "autoload-dev": { "psr-4": { "T\\": "tests/" } },
            }
            """);

        Assert.Equal(("a/b", "lib/vendor"), (project.Name, project.VendorDirectory));
        Assert.Equal(["src", "b", "c", "d", "e.php"], project.Autoload);
    }

    /// <summary>PHP writes an empty map as an empty list.</summary>
    [Theory]
    [InlineData("{}")]
    [InlineData("""{ "autoload": [], "config": [] }""")]
    public void Without_autoload_there_is_a_default_for_all(string json)
    {
        ComposerProject project = ComposerProject.Read(json);

        Assert.Equal((null, "vendor"), (project.Name, project.VendorDirectory));
        Assert.Empty(project.Autoload);
    }

    [Fact]
    public void Folders_that_do_not_exist_are_left_out()
    {
        string root = Directory.CreateTempSubdirectory("mutate-php-").FullName;
        Directory.CreateDirectory(Path.Combine(root, "src"));
        try
        {
            Assert.Equal(["src", "."], new ComposerProject(null, "vendor", ["src", "gone", "", "src"]).Sources(root));
        }
        finally
        {
            TestFolder.Delete(root);
        }
    }
}
