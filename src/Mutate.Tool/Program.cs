using System.Text;
using MutateNet.Cli;
using MutateNet.Core;
using MutateNet.Tool;

Console.OutputEncoding = Encoding.UTF8;

using var signals = new StopSignals();
return await ToolStart.RunAsync(args, Environment.ProcessPath, HostMemory.IsLittle(), Environment.SetEnvironmentVariable, Console.Out, Console.Error, signals.Token);
