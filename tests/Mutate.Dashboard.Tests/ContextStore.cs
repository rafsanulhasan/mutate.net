using MutateNet.Testing;

namespace MutateNet.Dashboard.Tests;

/// <summary>A store whose answers take a moment, and that puts a context in place for the code that waits for them.</summary>
internal sealed class ContextStore(IReportStore store, CallersContext context) : IReportStore
{
    public Task InitializeAsync(CancellationToken cancellationToken) => Later(async () =>
    {
        await store.InitializeAsync(cancellationToken).ConfigureAwait(false);
        return true;
    });

    public Task<long> SaveAsync(ReportUpload upload, CancellationToken cancellationToken) => Later(() => store.SaveAsync(upload, cancellationToken));

    public Task<StoredReport?> GetLatestAsync(string project, string version, string module, CancellationToken cancellationToken) =>
        Later(() => store.GetLatestAsync(project, version, module, cancellationToken));

    public Task<IReadOnlyList<StoredReport>> GetLatestPerModuleAsync(string project, string version, CancellationToken cancellationToken) =>
        Later(() => store.GetLatestPerModuleAsync(project, version, cancellationToken));

    public Task<IReadOnlyList<ScorePoint>> GetHistoryAsync(string project, string version, string? module, int limit, CancellationToken cancellationToken) =>
        Later(() => store.GetHistoryAsync(project, version, module, limit, cancellationToken));

    public Task<IReadOnlyList<ProjectSummary>> ListProjectsAsync(CancellationToken cancellationToken) => Later(() => store.ListProjectsAsync(cancellationToken));

    public Task<IReadOnlyList<VersionSummary>> ListVersionsAsync(string project, CancellationToken cancellationToken) => Later(() => store.ListVersionsAsync(project, cancellationToken));

    // Not async itself: such a method gives the code after the call its own context back.
    private Task<T> Later<T>(Func<Task<T>> call)
    {
        context.Enter();
        return End();

        async Task<T> End()
        {
            await Task.Delay(1, CancellationToken.None).ConfigureAwait(false);
            return await call().ConfigureAwait(false);
        }
    }
}
