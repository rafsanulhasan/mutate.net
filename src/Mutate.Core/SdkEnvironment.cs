namespace MutateNet.Core;

/// <summary>
/// What the <c>dotnet</c> command leaves in the environment of the programs that it starts, from a build or from <c>dotnet test</c>: where its own
/// SDK is. A <c>dotnet build</c> that mutate.net starts for a project with another SDK in its global.json would mix the two and fail.
/// </summary>
public static class SdkEnvironment
{
    /// <summary>Takes those variables out of this process's environment, and so out of that of every program it starts.</summary>
    public static void Leave() => Leave(Environment.GetEnvironmentVariable, name => Environment.SetEnvironmentVariable(name, null));

    /// <summary>As above. A path that somebody set to another folder stays.</summary>
    internal static void Leave(Func<string, string?> get, Action<string> remove)
    {
        const string Extensions = "MSBuildExtensionsPath";
        const string Sdks = "MSBuildSDKsPath";
        if (get(Extensions) is { Length: > 0 } folder && get(Sdks) is { } sdks
            && Path.TrimEndingDirectorySeparator(sdks) == Path.Combine(Path.TrimEndingDirectorySeparator(folder), "Sdks"))
        {
            remove(Extensions);
            remove(Sdks);
        }
    }
}
