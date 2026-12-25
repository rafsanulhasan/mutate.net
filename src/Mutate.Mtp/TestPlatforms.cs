using System.Collections.Concurrent;
using System.Text.Json;

namespace MutateNet.Mtp;

/// <summary>Starts test hosts on the platform a test project uses. Tests of the runners start hosts of their own instead.</summary>
internal interface ITestPlatforms
{
    /// <inheritdoc cref="VsTestHost.IsVsTestProject"/>
    bool IsVsTestProject(string testApplication);

    /// <inheritdoc cref="VsTestHost.IsAvailable"/>
    bool HasVsTestHost(string testApplication);

    /// <inheritdoc cref="MtpHost.StartAsync"/>
    Task<TestHost> StartMtpAsync(string testApplication, ControlPage page, RunSettings? settings, CancellationToken cancellationToken);

    /// <inheritdoc cref="VsTestHost.StartAsync(string, ControlPage, ConcurrentDictionary{string, JsonElement}, RunSettings, CancellationToken)"/>
    Task<TestHost> StartVsTestAsync(string testApplication, ControlPage page, ConcurrentDictionary<string, JsonElement> testCases, RunSettings? settings, CancellationToken cancellationToken);

    /// <inheritdoc cref="CpuWindow.CpuTime"/>
    TimeSpan? CpuTime(int processId);
}

/// <summary>The real ones: a process for each host.</summary>
internal sealed class TestPlatforms : ITestPlatforms
{
    public bool IsVsTestProject(string testApplication) => VsTestHost.IsVsTestProject(testApplication);

    public bool HasVsTestHost(string testApplication) => VsTestHost.IsAvailable(testApplication);

    public async Task<TestHost> StartMtpAsync(string testApplication, ControlPage page, RunSettings? settings, CancellationToken cancellationToken) =>
        await MtpHost.StartAsync(testApplication, page, settings, cancellationToken).ConfigureAwait(false);

    public async Task<TestHost> StartVsTestAsync(string testApplication, ControlPage page, ConcurrentDictionary<string, JsonElement> testCases, RunSettings? settings, CancellationToken cancellationToken) =>
        await VsTestHost.StartAsync(testApplication, page, testCases, settings, cancellationToken).ConfigureAwait(false);

    public TimeSpan? CpuTime(int processId) => CpuWindow.CpuTime(processId);
}
