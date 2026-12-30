namespace MutateNet.Core.Tests;

/// <summary>Reports for the tests of the renderings.</summary>
internal static class Sample
{
    /// <summary>02:30 in a zone two hours ahead of UTC, so a report that forgets to convert it shows another day's time.</summary>
    public static readonly DateTimeOffset Start = new(2026, 3, 4, 2, 30, 15, TimeSpan.FromHours(2));

    /// <summary>The source of <c>Accounts/Account.cs</c> in <see cref="Full"/>, with Windows line endings.</summary>
    public const string AccountSource =
        "class Account\r\n{\r\n    static int s_limit = 10 + 1;\r\n    bool Low(int a) => a < s_limit && a > 0;\r\n    int Sum(int a, int b)\r\n    {\r\n        return a + b;\r\n    }\r\n}\r\n";

    public static Mutant Mutant(
        int id, MutantStatus status, int line = 1, int column = 1, string original = "a < b", string replacement = "a <= b",
        string file = "Calc.cs", string mutator = "rel.lt-to-le", int? endLine = null, int? endColumn = null, string? origin = null) => new()
        {
            Id = id,
            Key = new MutantKey((ulong)id),
            MutatorId = mutator,
            Description = "a change",
            FilePath = file,
            Location = new SourceLocation(line, column, endLine ?? line, endColumn ?? column + original.Length, 0, original.Length),
            OriginalText = original,
            ReplacementText = replacement,
            Origin = origin,
            Status = status,
        };

    public static MutationBuildResult Project(string name, string path, string language, Mutant[] mutants, params string[] errors) => new()
    {
        ProjectName = name,
        ProjectPath = path,
        Language = language,
        Mutants = mutants,
        Errors = errors,
        Timings = new PhaseTimings(),
    };

    public static MutationReport Report(MutationThresholds? thresholds, params MutationBuildResult[] projects) =>
        MutationReport.Create("1.2.3", Start, Start.AddMilliseconds(12340), projects, thresholds);

    public static MutationReport Report(params Mutant[] mutants) =>
        Report(null, Project("Calc", "/repo/Calc.csproj", "csharp", mutants));

    /// <summary>Two projects with every outcome and everything a report can say about a mutant and a run.</summary>
    public static MutationReport Full()
    {
        const string Account = "Accounts/Account.cs";
        const string Ledger = "Ledger|`old`.cs";
        Mutant initializer = Mutant(1, MutantStatus.Survived, 3, 26, "10 + 1", "10 - 1", Account, "arith.plus-to-minus");
        initializer.Static = true;
        initializer.CoveringTests = 12;
        initializer.TestMilliseconds = 1200;
        initializer.StatusReason = "No test failed.";

        // On one line, not in the order of their columns or ids.
        Mutant right = Mutant(4, MutantStatus.Survived, 4, 39, "a > 0", "a >= 0", Account, "rel.gt-to-ge");
        right.CoveringTests = 1;
        Mutant left = Mutant(3, MutantStatus.Killed, 4, 24, "a < s_limit", "a <= s_limit", Account);
        left.KillingTest = "AccountTests.Low(a: \"<10>\")";
        left.CoveringTests = 1;
        left.KillConfirmed = true;
        left.Reused = true;
        Mutant leftAgain = Mutant(2, MutantStatus.NoCoverage, 4, 24, "a < s_limit", "a > s_limit", Account, "rel.lt-to-gt");
        leftAgain.CoveringTests = 0;

        Mutant block = Mutant(5, MutantStatus.NoCoverage, 6, 5, "{\n        return a + b;\n    }", "{\n    return default!;\n}", Account, "block.remove", endLine: 8, endColumn: 6);
        Mutant timeout = Mutant(6, MutantStatus.Timeout, 7, 16, "a + b", "a * b", Account, "arith.plus-to-mul");
        timeout.StatusReason = "Did not finish within 5000 ms.";
        timeout.CoveringTests = 3;
        Mutant loop = Mutant(7, MutantStatus.HitLimit, 7, 16, "a + b", "a - b", Account, "arith.plus-to-minus");

        Mutant compile = Mutant(8, MutantStatus.CompileError, 1, 1, "x", "y", Ledger);
        compile.StatusReason = "CS0103";
        Mutant crash = Mutant(9, MutantStatus.RuntimeError, 2, 1, "x", "z", Ledger, origin: "il");
        Mutant ignored = Mutant(10, MutantStatus.Ignored, 3, 1, "x", "z", Ledger);
        ignored.Static = true;
        ignored.StatusReason = SchedulerOptions.IgnoredStaticReason;
        Mutant killedStatic = Mutant(11, MutantStatus.Killed, 4, 1, "p | `q`\r\nr", "p & q", Ledger);
        killedStatic.Static = true;
        killedStatic.Reused = true;
        killedStatic.TestMilliseconds = 900;
        Mutant pipe = Mutant(12, MutantStatus.Survived, 5, 1, "p | `q`\r\nr", "p & q", Ledger);
        Mutant pending = Mutant(13, MutantStatus.Pending, 6, 1, "x", "y", Ledger);

        Mutant unclear = Mutant(16, MutantStatus.Unconfirmed, 7, 1, "x", "z", Ledger);
        unclear.StatusReason = "Did not finish within 5000 ms. Its tests do not pass in time without the mutant either.";

        MutationReport report = MutationReport.Create(
            "1.2.3-preview<4>",
            Start,
            Start.AddMilliseconds(12340),
            [
                Project("Bank.Core", "/repo/src/Bank.Core/Bank.Core.csproj", "csharp", [initializer, right, left, leftAgain, block, timeout, loop, compile, crash, ignored, killedStatic, pipe, pending, unclear]),
                Project("Bank.Web", "/repo/src/web/package.json", "typescript", [], "npm failed <1>", "tsc failed"),
                Project("Bank.Api", "/repo/src/api/go.mod", "go", [Mutant(14, MutantStatus.Killed, file: "api.go"), Mutant(15, MutantStatus.Survived, 2, file: "api.go")]),
            ],
            new MutationThresholds(90, 65.5, 12.25),
            new SchedulerResult(10, TimeSpan.Zero, TimeSpan.Zero, 10)
            {
                ConfirmedKills = 1,
                FlakyTests = ["Tests.Clock", "Tests.Network"],
                Untested = 4,
                IncompleteReason = "The --time-budget of 5 min <ran> out.",
            },
            coverage: new Dictionary<string, CodeCoverage>
            {
                ["/repo/src/Bank.Core/Bank.Core.csproj"] = BankCoverage(),
                ["/repo/src/api/go.mod"] = ApiCoverage(),
            });
        return report;
    }

    // Lines 3 and 7 did not run and line 4 only in one of its two ways; another file has no mutants.
    private static CodeCoverage BankCoverage()
    {
        const string Account = "Accounts/Account.cs";
        var coverage = new CodeCoverage();
        foreach (int line in (int[])[3, 4, 6, 7, 8])
        {
            coverage.AddLine(Account, line, covered: line is not (3 or 7));
        }

        coverage.AddBranch(Account, "Low#0.0", 4, covered: true);
        coverage.AddBranch(Account, "Low#0.1", 4, covered: false);
        coverage.AddMethod(Account, "Low", covered: true);
        coverage.AddMethod(Account, "Sum", covered: false);
        coverage.AddLine("Accounts/<Empty>.cs", 1, covered: true);
        coverage.AddMethod("Accounts/<Empty>.cs", "Empty", covered: true);
        return coverage;
    }

    // Without branches, as some tools measure it.
    private static CodeCoverage ApiCoverage()
    {
        var coverage = new CodeCoverage { HasBranches = false };
        coverage.AddNote("No <branches> here.");
        coverage.AddLine("api.go", 1, covered: true);
        coverage.AddMethod("api.go", "main", covered: true);
        return coverage;
    }

    public static string? FullSource(ReportProject project, string file) => file == "Accounts/Account.cs" ? AccountSource : null;
}
