namespace MutateNet.Dashboard.Tests;

/// <summary>A mocked service manager, which records what it is told to do.</summary>
internal sealed class FakeManager
{
    public FakeManager(string root)
    {
        Paths = new(Path.Combine(root, "settings"), Path.Combine(root, "data"));
        Mock.Paths.Returns(_ => Paths);
        Mock.Note.Returns(_ => Note);
        Mock.GetState().Returns(_ => State);
        Mock.When(m => m.Install(Arg.Any<string>())).Do(call => Record($"Install {call.Arg<string>()}", InstallError));
        Mock.When(m => m.Uninstall()).Do(_ => Record("Uninstall"));
        Mock.When(m => m.Start()).Do(_ => Record("Start", StartError));
        Mock.When(m => m.Stop()).Do(_ => Record("Stop"));
    }

    public IServiceManager Mock { get; } = Substitute.For<IServiceManager>();

    public List<string> Calls { get; } = [];

    public ServiceState State { get; set; }

    public string? StartError { get; init; }

    public string? InstallError { get; set; }

    public string? Note { get; init; }

    public ServicePaths Paths { get; init; }

    private void Record(string call, string? error = null)
    {
        Calls.Add(call);
        if (error is not null)
        {
            throw new ServiceException(error);
        }
    }
}

/// <summary>Mocks the system's commands and records them; every one succeeds unless it has an answer here.</summary>
internal sealed class FakeRunner
{
    public FakeRunner() => Mock.Run(Arg.Any<string>(), Arg.Any<string[]>()).Returns(command =>
    {
        string[] args = command.ArgAt<string[]>(1);
        string call = $"{command.ArgAt<string>(0)} {string.Join(' ', args)}";
        Calls.Add(call);
        return Query is not null && args[0] == "query" ? Query() : Answers.GetValueOrDefault(call, (0, ""));
    });

    public ICommandRunner Mock { get; } = Substitute.For<ICommandRunner>();

    public Dictionary<string, (int ExitCode, string Output)> Answers { get; } = [];

    /// <summary>Answers 'sc.exe query', for a state that changes.</summary>
    public Func<(int ExitCode, string Output)>? Query { get; set; }

    public List<string> Calls { get; } = [];
}
