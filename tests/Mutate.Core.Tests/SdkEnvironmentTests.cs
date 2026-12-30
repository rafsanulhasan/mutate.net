using Shouldly;

namespace MutateNet.Core.Tests;

public sealed class SdkEnvironmentTests
{
    [Theory]
    [InlineData("sdk", "sdk/Sdks", 2)]
    [InlineData("sdk/", "sdk/Sdks/", 2)]
    [InlineData("sdk", "mine/Sdks", 0)]
    [InlineData("", "sdk/Sdks", 0)]
    [InlineData("sdk", null, 0)]
    [InlineData(null, "sdk/Sdks", 0)]
    public void Only_what_the_dotnet_command_set_is_removed(string? extensions, string? sdks, int removed)
    {
        static string? Here(string? path) => path?.Replace('/', Path.DirectorySeparatorChar);
        var environment = new Dictionary<string, string?> { ["MSBuildExtensionsPath"] = Here(extensions), ["MSBuildSDKsPath"] = Here(sdks) };

        Should.NotThrow(() => SdkEnvironment.Leave(environment.GetValueOrDefault, name => environment.Remove(name)));

        environment.Count.ShouldBe(2 - removed);
    }
}
