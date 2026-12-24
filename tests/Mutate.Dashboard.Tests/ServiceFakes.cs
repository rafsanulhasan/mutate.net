namespace MutateNet.Dashboard.Tests;

internal sealed class FakeManager(string root) : IServiceManager
{
    public List<string> Calls { get; } = [];

    public ServiceState State { get; set; }

    public string? StartError { get; init; }

    public string? InstallError { get; set; }

    public string? Note { get; init; }

    public ServicePaths Paths { get; init; } = new(Path.Combine(root, "settings"), Path.Combine(root, "data"));

    public ServiceState GetState() => State;

    public void Install(string program)
    {
        Calls.Add($"Install {program}");
        if (InstallError is not null)
        {
            throw new ServiceException(InstallError);
        }
    }

    public void Uninstall() => Calls.Add("Uninstall");

    public void Start()
    {
        Calls.Add("Start");
        if (StartError is not null)
        {
            throw new ServiceException(StartError);
        }
    }

    public void Stop() => Calls.Add("Stop");
}

/// <summary>Records commands; every one succeeds unless it has an answer here.</summary>
internal sealed class FakeRunner : ICommandRunner
{
    public Dictionary<string, (int ExitCode, string Output)> Answers { get; } = [];

    /// <summary>Answers 'sc.exe query', for a state that changes.</summary>
    public Func<(int ExitCode, string Output)>? Query { get; set; }

    public List<string> Calls { get; } = [];

    public (int ExitCode, string Output) Run(string file, params string[] args)
    {
        string call = $"{file} {string.Join(' ', args)}";
        Calls.Add(call);
        return Query is not null && args[0] == "query" ? Query() : Answers.GetValueOrDefault(call, (0, ""));
    }
}
