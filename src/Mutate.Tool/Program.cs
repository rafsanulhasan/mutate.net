using System.Text;
using MutateNet.Cli;

Console.OutputEncoding = Encoding.UTF8;

using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cancellation.Cancel();
};

// One entry point for both front ends: the dotnet tool is invoked as "dotnet mutate", the standalone binary as "mutate".
string commandName = Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet-mutate" ? "dotnet mutate" : "mutate";
return await CliApp.RunAsync(args, commandName, Console.Out, Console.Error, cancellation.Token);
