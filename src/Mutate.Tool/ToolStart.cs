using MutateNet.Cli;
using MutateNet.Core;

namespace MutateNet.Tool;

/// <summary>What the program does before and around a run. Everything it reads from the process comes in from outside, so a test can call it without starting a process.</summary>
internal static class ToolStart
{
    /// <summary>
    /// Runs a command line and gives the exit code. One entry point serves both front ends: the dotnet tool is started as "dotnet mutate", the
    /// standalone program as "mutate", and the path of the program that runs tells them apart.
    /// </summary>
    public static Task<int> RunAsync(
        string[] args, string? processPath, bool littleMemory, Action<string, string> setVariable, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        SdkEnvironment.Leave();
        if (littleMemory)
        {
            // MSBuild keeps a process for each core, 200 MB each, for a next build that a run does not need.
            setVariable("MSBUILDDISABLENODEREUSE", "1");
        }

        string commandName = Path.GetFileNameWithoutExtension(processPath) == "dotnet-mutate" ? "dotnet mutate" : "mutate";
        return CliApp.RunAsync(args, commandName, output, error, cancellationToken);
    }
}
