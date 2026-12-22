namespace MutateNet.Core;

/// <summary>
/// Splits a mutant's covering tests, fastest first, into stages: one run request each, the next only when every test
/// of the one before passed. Test frameworks run the tests of one request in their own order (xUnit runs classes in
/// parallel), so stopping at the first failure inside a request still waits for slow tests that started meanwhile; a
/// kill by a fast unit test then pays for the slow integration tests that also cover the code. A stage costs one
/// more request (the runner's fixed overhead per request), so only a slow enough tail gets a stage of its own.
/// </summary>
public static class TestStages
{
    /// <summary>The default most stages a mutant's tests are split into.</summary>
    public const int DefaultMaxStages = 3;

    /// <summary>The first stage holds at least this much test time (or the request overhead, if that is more).</summary>
    public static readonly TimeSpan MinFirstStage = TimeSpan.FromMilliseconds(20);

    /// <summary>Each later stage may hold this many times the time of the stages before it (and their overhead).</summary>
    public const int Growth = 4;

    /// <summary>
    /// Where each stage ends (exclusive indexes into <paramref name="durations"/>; the last is its count). The first
    /// stage takes the fastest tests up to the larger of <paramref name="overhead"/> and <see cref="MinFirstStage"/>;
    /// each later stage up to <see cref="Growth"/> times what came before, so a survivor pays at most a few requests
    /// more. A last stage whose tests take less than the overhead joins the one before: a request of its own would cost
    /// more than it could save. With no overhead measured, or <paramref name="maxStages"/> 1, everything is one stage.
    /// </summary>
    /// <param name="durations">The baseline durations of the tests, fastest first.</param>
    /// <param name="overhead">The fixed cost of one run request.</param>
    /// <param name="maxStages">The most stages to make.</param>
    public static IReadOnlyList<int> Split(IReadOnlyList<TimeSpan> durations, TimeSpan overhead, int maxStages = DefaultMaxStages)
    {
        ArgumentNullException.ThrowIfNull(durations);
        int count = durations.Count;
        if (count < 2 || maxStages <= 1 || overhead <= TimeSpan.Zero)
        {
            return [count];
        }

        var ends = new List<int>(maxStages);
        TimeSpan limit = overhead > MinFirstStage ? overhead : MinFirstStage;
        TimeSpan before = TimeSpan.Zero;
        TimeSpan stage = TimeSpan.Zero;
        int stageStart = 0;
        for (int i = 0; i < count; i++)
        {
            TimeSpan duration = durations[i] < TimeSpan.Zero ? TimeSpan.Zero : durations[i];
            if (i > stageStart && stage + duration > limit && ends.Count < maxStages - 1)
            {
                ends.Add(i);
                before += stage;
                stage = TimeSpan.Zero;
                stageStart = i;
                limit = (before + overhead) * Growth;
            }

            stage += duration;
        }

        ends.Add(count);

        // A tail shorter than a request's overhead is not worth a request of its own.
        while (ends.Count > 1 && Sum(durations, ends[^2], ends[^1]) < overhead)
        {
            ends.RemoveAt(ends.Count - 2);
        }

        return ends;
    }

    private static TimeSpan Sum(IReadOnlyList<TimeSpan> durations, int from, int to)
    {
        TimeSpan sum = TimeSpan.Zero;
        for (int i = from; i < to; i++)
        {
            sum += durations[i] < TimeSpan.Zero ? TimeSpan.Zero : durations[i];
        }

        return sum;
    }
}
