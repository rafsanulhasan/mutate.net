using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.Extensions.TestFramework;
using Microsoft.Testing.Platform.Messages;
using Microsoft.Testing.Platform.Requests;

namespace MutateNet.FakeTestApp;

/// <summary>Finds the same tests every time and runs them one after another.</summary>
internal sealed class ScriptedFramework : ITestFramework, IDataProducer
{
    private static readonly string[] s_tests = ["b-passes", "a-fails", "skipped", "errors", "times-out", "environment", "waits-for-cancel", "ignores-cancel", "crashes", "c-passes"];

    /// <summary>An assembly that is only there in the tests of code coverage: "shops" calls the Run method of its Shop class.</summary>
    private static string ShopPath => Path.Combine(AppContext.BaseDirectory, "Shop.dll");

    public string Uid => "scripted";

    public string Version => "1.0";

    public string DisplayName => "Scripted";

    public string Description => "Tests that do what their id says";

    public Type[] DataTypesProduced => [typeof(TestNodeUpdateMessage)];

    public Task<bool> IsEnabledAsync() => Task.FromResult(true);

    public Task<CreateTestSessionResult> CreateTestSessionAsync(CreateTestSessionContext context) =>
        Task.FromResult(new CreateTestSessionResult { IsSuccess = true });

    public Task<CloseTestSessionResult> CloseTestSessionAsync(CloseTestSessionContext context) =>
        Task.FromResult(new CloseTestSessionResult { IsSuccess = true });

    public async Task ExecuteRequestAsync(ExecuteRequestContext context)
    {
        Task PublishAsync(string uid, params IProperty[] properties) =>
            context.MessageBus.PublishAsync(this, new TestNodeUpdateMessage(context.Request.Session.SessionUid, new TestNode { Uid = uid, DisplayName = uid, Properties = new PropertyBag(properties) }));

        try
        {
            if (context.Request is DiscoverTestExecutionRequest)
            {
                // A test is there only once it is discovered, not when it is said to run or when it is a group.
                await PublishAsync("group");
                await PublishAsync("running", InProgressTestNodeStateProperty.CachedInstance);
                foreach (string test in File.Exists(ShopPath) ? [.. s_tests, "shops"] : s_tests)
                {
                    await PublishAsync(test, DiscoveredTestNodeStateProperty.CachedInstance,
                        new TestFileLocationProperty("Tests.cs", new LinePositionSpan(new LinePosition(3, 0), new LinePosition(5, 0))),
                        new TestMethodIdentifierProperty("Tests", "Shop", "Cart", "Adds", 0, ["System.Int32"], "System.Void"),
                        new TestMetadataProperty("Category", "Fast"));
                }
            }
            else if (context.Request is RunTestExecutionRequest { Filter: TestNodeUidListFilter filter })
            {
                foreach (TestNodeUid uid in filter.TestNodeUids)
                {
                    IProperty state = await RunAsync(uid.Value, context.CancellationToken);
                    var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
                    await PublishAsync(uid.Value, state, new TimingProperty(new TimingInfo(start, start.AddMilliseconds(7), TimeSpan.FromMilliseconds(7))));
                }
            }
        }
        finally
        {
            context.Complete();
        }
    }

    private static async Task<IProperty> RunAsync(string test, CancellationToken cancellationToken)
    {
        switch (test)
        {
            case "a-fails":
                return new FailedTestNodeStateProperty(new InvalidOperationException("no"), "no");
            case "errors":
                return new ErrorTestNodeStateProperty("broken");
            case "shops":
                System.Reflection.Assembly.LoadFrom(ShopPath).GetType("Shop", throwOnError: true)!.GetMethod("Run")!.Invoke(null, null);
                break;
            case "times-out":
                return new TimeoutTestNodeStateProperty("late");
            case "skipped":
                return new SkippedTestNodeStateProperty("later");
            case "environment":
                string[] names = ["MUTATE_CONTROL_FILE", "MUTATE_ACTIVE_MUTANT", "MUTATE_CAPTURE_COVERAGE", "DOTNET_TieredPGO", "DOTNET_GCgen0size", "DOTNET_Thread_DefaultStackSize",
                    "TUNIT_DISABLE_HTML_REPORTER", "TUNIT_DISABLE_JSON_REPORT", "TUNIT_DISABLE_GITHUB_REPORTER", "TUNIT_DISABLE_JUNIT_REPORTER", "TUNIT_DISABLE_ARTIFACT_UPLOAD"];
                return new FailedTestNodeStateProperty(string.Join(';', names.Select(n => $"{n}={Environment.GetEnvironmentVariable(n)}")));
            case "waits-for-cancel":
                await Task.Delay(Timeout.Infinite, cancellationToken);
                break;
            case "ignores-cancel":
                await Task.Delay(TimeSpan.FromMinutes(1), CancellationToken.None);
                break;
            case "crashes":
                await Console.Error.WriteLineAsync("falling over".AsMemory(), cancellationToken);
                Environment.Exit(3);
                break;
        }

        return PassedTestNodeStateProperty.CachedInstance;
    }
}
