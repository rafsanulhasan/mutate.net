using System.Runtime.CompilerServices;

namespace MutateNet.Mtp.Tests;

internal static class CleanEnvironment
{
    /// <summary>What the machine sets for dotnet would hide whether mutate.net passes it on. Before any test runs, so none sees it change.</summary>
    [ModuleInitializer]
    internal static void Clear()
    {
        Environment.SetEnvironmentVariable("DOTNET_NOLOGO", null);
        Environment.SetEnvironmentVariable("DOTNET_CLI_TELEMETRY_OPTOUT", null);
    }
}
