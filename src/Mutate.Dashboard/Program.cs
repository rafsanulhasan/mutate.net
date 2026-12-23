using System.Diagnostics;
using Microsoft.Extensions.Hosting.WindowsServices;
using MutateNet.Dashboard;

#pragma warning disable CA1416 // The event log is only written to by a Windows service.
var program = new DashboardProgram(Console.Out, Console.Error, WindowsServiceHelpers.IsWindowsService(),
    (source, message) => EventLog.WriteEntry(source, message, EventLogEntryType.Error));
#pragma warning restore CA1416
return await program.RunAsync(args, Environment.GetEnvironmentVariable("ASPNETCORE_HTTP_PORTS")).ConfigureAwait(false);
