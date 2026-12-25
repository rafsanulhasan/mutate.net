using MutateNet.Testing;
using MutantParallel = MutateNet.Runtime.Source.MutantParallel;

namespace MutateNet.CSharp.Tests;

/// <summary>What the mutants of Task.WhenAll, Task.WhenAny and the parallel loops do instead.</summary>
public sealed class RuntimeParallelTests
{
    private static readonly Task s_never = new TaskCompletionSource().Task;
    private static readonly Task<int> s_neverANumber = new TaskCompletionSource<int>().Task;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static Task<T> Soon<T>(Task<T> task) => task.WaitAsync(TimeSpan.FromSeconds(20), Token);

    private static Task Soon(Task task) => task.WaitAsync(TimeSpan.FromSeconds(20), Token);

    [Fact]
    public async Task Instead_of_all_the_first_is_waited_for()
    {
        Task failed = Task.FromException(new FormatException("bad"));

        await Assert.MultipleAsync(
            () => Should.NotThrowAsync(() => Soon(MutantParallel.WhenFirst(s_never, Task.CompletedTask))),
            () => Should.NotThrowAsync(() => Soon(MutantParallel.WhenFirst(new List<Task> { s_never, failed }))),
            // One alone is waited for as before, and its failure is not hidden.
            () => Should.ThrowAsync<FormatException>(() => Soon(MutantParallel.WhenFirst(failed))),
            () => Should.NotThrowAsync(() => Soon(MutantParallel.WhenFirst())));
        MutantParallel.WhenFirst(s_never).IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public async Task Of_the_results_only_the_first_is_there()
    {
        Task<int> failed = Task.FromException<int>(new FormatException("bad"));

        await Assert.MultipleAsync(
            async () => (await Soon(MutantParallel.WhenFirst(s_neverANumber, Task.FromResult(7), s_neverANumber))).ShouldBe([0, 7, 0]),
            async () => (await Soon(MutantParallel.WhenFirst(new List<Task<int>> { Task.FromResult(7), Task.FromResult(8) }))).ShouldBe([7, 0]),
            async () => (await Soon(MutantParallel.WhenFirst(s_neverANumber, failed))).ShouldBe([0, 0]),
            async () => (await Soon(MutantParallel.WhenFirst(Task.FromResult(7)))).ShouldBe([7]),
            () => Should.ThrowAsync<FormatException>(() => Soon(MutantParallel.WhenFirst(failed))),
            async () => (await Soon(MutantParallel.WhenFirst(Array.Empty<Task<int>>()))).ShouldBeEmpty());
    }

    [Fact]
    public async Task Instead_of_the_first_all_are_waited_for_and_the_last_is_given()
    {
        var first = new TaskCompletionSource();
        var second = new TaskCompletionSource();
        Task<Task> last = MutantParallel.WhenLast(first.Task, second.Task);

        second.SetResult();
        last.IsCompleted.ShouldBeFalse();
        first.SetResult();

        await Assert.MultipleAsync(
            async () => (await Soon(last)).ShouldBeSameAs(first.Task),
            async () => (await Soon(MutantParallel.WhenLast(new List<Task> { first.Task, second.Task }))).ShouldBeSameAs(second.Task),
            async () => (await Soon(MutantParallel.WhenLast(first.Task))).ShouldBeSameAs(first.Task),
            () => Should.ThrowAsync<FormatException>(() => Soon(MutantParallel.WhenLast(Task.FromException(new FormatException("bad")), Task.CompletedTask))));
    }

    [Fact]
    public async Task The_last_result_is_given_too()
    {
        var first = new TaskCompletionSource<int>();
        Task<int> second = Task.FromResult(2);
        Task<Task<int>> last = MutantParallel.WhenLast(first.Task, second);
        last.IsCompleted.ShouldBeFalse();
        first.SetResult(1);

        await Assert.MultipleAsync(
            async () => (await await Soon(last)).ShouldBe(1),
            async () => (await await Soon(MutantParallel.WhenLast(new List<Task<int>> { first.Task, second }))).ShouldBe(2),
            async () => (await await Soon(MutantParallel.WhenLast(second))).ShouldBe(2),
            () => Should.ThrowAsync<FormatException>(() => Soon(MutantParallel.WhenLast(Task.FromException<int>(new FormatException("bad")), second))));
    }

    [Fact]
    public async Task With_a_single_task_that_failed_nothing_fails_as_before() => await Assert.MultipleAsync(
        () => Should.NotThrowAsync(() => Soon(MutantParallel.WhenLast(Task.FromException(new FormatException("bad"))))),
        () => Should.NotThrowAsync(() => Soon(MutantParallel.WhenLast(Task.FromException<int>(new FormatException("bad"))))));

    [Fact]
    public void A_loop_gets_only_its_first_item()
    {
        int asked = 0;

        Assert.Multiple(
            () => MutantParallel.FirstItem(Items()).ShouldBe([1]),
            () => asked.ShouldBe(1),
            () => MutantParallel.FirstItem(Array.Empty<int>()).ShouldBeEmpty(),
            // The loop says itself that there is nothing to go through.
            () => Should.NotThrow(() => MutantParallel.FirstItem<int>(null!)).ShouldBeNull());

        IEnumerable<int> Items()
        {
            for (int i = 1; i <= 3; i++)
            {
                asked++;
                yield return i;
            }
        }
    }

    [Fact]
    public void A_loop_runs_one_item_at_a_time_with_the_rest_of_its_options()
    {
        using var stop = new CancellationTokenSource();
        TaskScheduler scheduler = new ConcurrentExclusiveSchedulerPair().ConcurrentScheduler;

        ParallelOptions options = MutantParallel.OneAtATime(new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = stop.Token, TaskScheduler = scheduler });
        ParallelOptions until = MutantParallel.OneAtATimeUntil(stop.Token);

        Assert.Multiple(
            () => (options.MaxDegreeOfParallelism, options.CancellationToken, options.TaskScheduler).ShouldBe((1, stop.Token, scheduler)),
            () => (until.MaxDegreeOfParallelism, until.CancellationToken).ShouldBe((1, stop.Token)),
            () => Should.NotThrow(() => MutantParallel.OneAtATime(null!)).ShouldBeNull());
    }

    [Fact]
    public async Task A_loop_that_fails_seems_to_have_worked_and_one_that_was_canceled_does_not()
    {
        var going = new TaskCompletionSource();
        Task ignored = MutantParallel.IgnoreFailures(going.Task);
        ignored.IsCompleted.ShouldBeFalse();
        going.SetException(new FormatException("bad"));

        await Assert.MultipleAsync(
            () => Should.NotThrowAsync(() => Soon(ignored)),
            () => Should.NotThrowAsync(() => Soon(MutantParallel.IgnoreFailures(Task.CompletedTask))),
            () => Should.ThrowAsync<TaskCanceledException>(() => Soon(MutantParallel.IgnoreFailures(Task.FromCanceled(new CancellationToken(true))))));
    }

    [Fact]
    public async Task Nothing_goes_back_to_the_context_of_the_caller()
    {
        var context = new CallersContext();
        var other = new TaskCompletionSource<int>();

        await context.CheckAsync(() => MutantParallel.WhenFirst(context.Later(1), other.Task));
        await context.CheckAsync(() => MutantParallel.WhenLast(context.Later(1), Task.FromResult(2)));
        await context.CheckAsync(() => MutantParallel.IgnoreFailures(context.Later(1)));
    }
}
