using MutateNet.Cli;

namespace MutateNet.CSharp.Tests;

public sealed class VersionTests
{
    [Theory]
    [InlineData("1.0.0.0-preview2+abc123", "1.0.0-preview2")]
    [InlineData("1.0.0.0", "1.0.0")]
    [InlineData("1.0.0.1-preview2", "1.0.0.1-preview2")]
    [InlineData("1.2.3-beta+sha", "1.2.3-beta")]
    [InlineData("1.2.3", "1.2.3")]
    public void Shows_the_version_as_NuGet_does(string informational, string shown)
    {
        Assert.Equal(shown, CliApp.NormalizeVersion(informational));
    }
}
