using System.Text;
using MutateNet.Cli;
using MutateNet.Core;

Console.OutputEncoding = Encoding.UTF8;

using var signals = new StopSignals();
SdkEnvironment.Leave();

if (HostMemory.IsLittle())
{
    // MSBuild keeps a process for each core, 200 MB each, for a next build that a run does not need.
    Environment.SetEnvironmentVariable("MSBUILDDISABLENODEREUSE", "1");
}

// One entry point for both front ends: the dotnet tool is invoked as "dotnet mutate", the standalone binary as "mutate".
string commandName = Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet-mutate" ? "dotnet mutate" : "mutate";
return await CliApp.RunAsync(args, commandName, Console.Out, Console.Error, signals.Token);
