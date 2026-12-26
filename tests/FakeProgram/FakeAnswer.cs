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

    /// <summary>A file to write <see cref="FileText"/> to; its folder is made if needed.</summary>
    public string? FilePath { get; set; }

    /// <summary>The environment variable that names a file to write <see cref="FileText"/> to.</summary>
    public string? FileVariable { get; set; }

    /// <summary>The argument whose next argument names a file to write <see cref="FileText"/> to.</summary>
    public string? FileArgument { get; set; }

    /// <summary>The environment variable that names a folder to write <see cref="FileText"/> to, as <c>fake.txt</c>.</summary>
    public string? FolderVariable { get; set; }

    /// <summary>The argument whose next argument names a folder to write <see cref="FileText"/> to, as <see cref="FileName"/>.</summary>
    public string? FolderArgument { get; set; }

    /// <summary>The name of the file in <see cref="FolderArgument"/>'s folder.</summary>
    public string FileName { get; set; } = "fake.txt";

    /// <summary>The text of the file.</summary>
    public string FileText { get; set; } = "";

    /// <summary>
    /// For a program that serves requests: after <see cref="Output"/> it reads standard input to its end and gives each
    /// line the first reply that applies. Null for a program that does not read its input.
    /// </summary>
    public FakeReply[]? Replies { get; set; }

    /// <summary>Starts another process that goes on for a minute, to tell whether the whole process tree is stopped.</summary>
    public bool StartsChild { get; set; }
}

/// <summary>What a serving fake program does with a line of input.</summary>
public sealed class FakeReply
{
    /// <summary>Applies only when the line contains this; null applies always.</summary>
    public string? WhenInput { get; set; }

    /// <summary>How many lines it answers, over all processes; 0 for every line.</summary>
    public int Times { get; set; }

    /// <summary>What it writes to standard output, with <c>$id</c> replaced by the request's <c>"id"</c>.</summary>
    public string Output { get; set; } = "";

    /// <summary>What it writes to standard error.</summary>
    public string Error { get; set; } = "";

    /// <summary>Closes standard output for good before it waits, so that its reader sees the end while it still runs.</summary>
    public bool ClosesOutput { get; set; }

    /// <summary>Closes standard error for good before it waits.</summary>
    public bool ClosesError { get; set; }

    /// <summary>How long it waits before it answers.</summary>
    public int DelayMilliseconds { get; set; }

    /// <summary>The exit code to end with after the reply; null goes on.</summary>
    public int? ExitCode { get; set; }
}

/// <summary>One start of a fake program.</summary>
public sealed class FakeCall
{
    /// <summary>The name it was started by, to tell the tools of <see cref="FakeCommand.Tools"/> apart.</summary>
    public string Program { get; set; } = "";

    public string[] Arguments { get; set; } = [];

    public string Directory { get; set; } = "";

    public Dictionary<string, string> Variables { get; set; } = [];

    public int ProcessId { get; set; }

    /// <summary>The process it started with <see cref="FakeAnswer.StartsChild"/>.</summary>
    public int? ChildId { get; set; }

    /// <summary>When it started and ended, to tell which calls ran at the same time.</summary>
    public DateTime Started { get; set; }

    public DateTime Ended { get; set; }
}
