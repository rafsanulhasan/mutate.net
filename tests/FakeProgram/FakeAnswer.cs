namespace MutateNet.Testing;

/// <summary>What a fake program does when it is started. The first answer that applies is used.</summary>
public sealed class FakeAnswer
{
    /// <summary>Applies only when an argument equals this; null applies always.</summary>
    public string? WhenArgument { get; set; }

    /// <summary>Applies only when the environment has this, as <c>NAME=value</c>; null applies always.</summary>
    public string? WhenVariable { get; set; }

    /// <summary>How many calls it answers; 0 for every call.</summary>
    public int Times { get; set; }

    /// <summary>What it writes to standard output.</summary>
    public string Output { get; set; } = "";

    /// <summary>What it writes to standard error.</summary>
    public string Error { get; set; } = "";

    /// <summary>The exit code.</summary>
    public int ExitCode { get; set; }

    /// <summary>How long it waits before it ends.</summary>
    public int DelayMilliseconds { get; set; }

    /// <summary>The environment variable that names a file to write <see cref="FileText"/> to.</summary>
    public string? FileVariable { get; set; }

    /// <summary>The argument whose next argument names a file to write <see cref="FileText"/> to.</summary>
    public string? FileArgument { get; set; }

    /// <summary>The text of the file.</summary>
    public string FileText { get; set; } = "";
}

/// <summary>One start of a fake program.</summary>
public sealed class FakeCall
{
    public string[] Arguments { get; set; } = [];

    public string Directory { get; set; } = "";

    public Dictionary<string, string> Variables { get; set; } = [];

    /// <summary>When it started and ended, to tell which calls ran at the same time.</summary>
    public DateTime Started { get; set; }

    public DateTime Ended { get; set; }
}
