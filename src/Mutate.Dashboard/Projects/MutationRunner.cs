using System.Collections;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using MutateNet.Core;

namespace MutateNet.Dashboard;

/// <summary>What came of a run: the report's file, or why there is none, and the end of what it printed.</summary>
internal sealed record RunOutcome(string? Report, string? Error, string Log);

/// <summary>
/// Runs <c>mutate run</c> for an added project. That builds and executes the project's own code with the dashboard's
/// rights, so it happens only when the settings allow it (<c>Dashboard:Runs:Enabled</c>).
/// </summary>
internal sealed class MutationRunner(DashboardOptions options, ApiKeyValidator keys, IServer server)
{
    private const int MaxLog = 20_000;

    /// <summary>Runs in the project's folder and writes everything else to <paramref name="output"/>.</summary>
    public async Task<RunOutcome> RunAsync(ProjectSource source, string version, string directory, string output, CancellationToken cancellationToken)
    {
        if (!options.RunsEnabled)
        {
            throw new InvalidOperationException("Runs are off.");
        }

        Directory.CreateDirectory(output);
        string report = Path.Combine(output, ReportImporter.FileName);
        File.Delete(report);
        // Good for this project until the run ends.
        string key = keys.Lend(source.Project);
        try
        {
            string[] arguments =
            [
                "run", .. CommandArguments.Split(source.Arguments)!, "--reporter", "json", "--output", output,
                "--dashboard-project", source.Project, "--dashboard-version", version,
            ];
            ProcessResult result = await StartAsync(arguments, directory, Variables(key), cancellationToken).ConfigureAwait(false);
            string log = Tail($"{result.Output}\n{result.Error}".Trim());
            return result.TimedOut ? new RunOutcome(null, $"The run was stopped after {options.RunTimeout.TotalMinutes:0} minutes (Runs:TimeoutMinutes).", log)
                : result.ExitCode is not (0 or 3 or 4 or 5) ? new RunOutcome(null, $"The run failed with exit code {result.ExitCode}.", log)
                : File.Exists(report) ? new RunOutcome(report, null, log)
                : new RunOutcome(null, "The run wrote no report.", log);
        }
        finally
        {
            keys.TakeBack(key);
        }
    }

    private async Task<ProcessResult> StartAsync(string[] arguments, string directory, Dictionary<string, string?> variables, CancellationToken cancellationToken)
    {
        foreach (string[] command in Commands())
        {
            try
            {
                return await ProcessRunner.RunAsync(command[0], [.. command[1..], .. arguments], directory, variables, options.RunTimeout, cancellationToken).ConfigureAwait(false);
            }
            catch (InvalidOperationException)
            {
                // Not there: the next.
            }
        }

        throw new ProjectException("The dashboard's machine has no mutate.net on the PATH. Install it there for the account the dashboard runs as, or name the program in the setting Runs:Command.");
    }

    // The program of the settings, or the names and the place that the installers give it.
    internal IEnumerable<string[]> Commands() => options.RunCommand.Length > 0
        ? [[.. CommandArguments.Split(options.RunCommand) ?? [options.RunCommand]]]
        :
        [
            ["dotnet-mutate"], ["mutate"],
            [Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dotnet", "tools", "dotnet-mutate")],
        ];

    // The project's code sees its environment: nothing of the dashboard's settings may be in it.
    private Dictionary<string, string?> Variables(string key)
    {
        var variables = new Dictionary<string, string?>();
        foreach (string name in Environment.GetEnvironmentVariables().Cast<DictionaryEntry>().Select(e => (string)e.Key))
        {
            if (name.StartsWith("Dashboard__", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Dashboard:", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("ASPNETCORE_", StringComparison.OrdinalIgnoreCase) || name is "NOTIFY_SOCKET" or "MUTATE_DASHBOARD_API_KEY")
            {
                variables[name] = null;
            }
        }

        if (Address() is { } address)
        {
            variables["MUTATE_DASHBOARD_URL"] = address;
            variables["MUTATE_DASHBOARD_API_KEY"] = key;
            variables["MUTATE_DASHBOARD_LIVE"] = "1";
        }

        return variables;
    }

    // Where this dashboard listens, as this machine reaches it.
    private string? Address()
    {
        string? address = server.Features.Get<IServerAddressesFeature>()?.Addresses.OrderBy(a => a.StartsWith("https", StringComparison.OrdinalIgnoreCase)).FirstOrDefault();
        return address?.Replace("[::]", "localhost", StringComparison.Ordinal).Replace("0.0.0.0", "localhost", StringComparison.Ordinal)
            .Replace("*", "localhost", StringComparison.Ordinal).Replace("+", "localhost", StringComparison.Ordinal);
    }

    private static string Tail(string text) => text.Length > MaxLog ? "…" + text[^MaxLog..] : text;
}
