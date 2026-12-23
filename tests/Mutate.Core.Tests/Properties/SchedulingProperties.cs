using System.Globalization;
using CsCheck;

namespace MutateNet.Core.Tests.Properties;

public sealed class SchedulingProperties
{
    private static readonly Gen<TimeSpan> s_duration = Gen.Frequency((3, Gen.Int[0, 20]), (1, Gen.Int[0, 2000])).Select(ms => TimeSpan.FromMilliseconds(ms));

    private static TimeSpan Sum(IEnumerable<TimeSpan> times) => TimeSpan.FromTicks(times.Sum(t => t.Ticks));

    [Fact]
    public void Stages_cover_every_test_once_and_no_stage_is_longer_than_it_may_be_or_too_short_to_pay_off() =>
        Gen.Select(s_duration.Array[1, 40], Gen.Int[1, 60], Gen.Int[1, 5]).Sample(
            (durations, overheadMs, most) =>
            {
                Array.Sort(durations);
                TimeSpan overhead = TimeSpan.FromMilliseconds(overheadMs);

                IReadOnlyList<int> ends = TestStages.Split(durations, overhead, most);

                Assert.InRange(ends.Count, 1, most);
                Assert.Equal(durations.Length, ends[^1]);
                int start = 0;
                TimeSpan limit = overhead > TestStages.MinFirstStage ? overhead : TestStages.MinFirstStage;
                for (int i = 0; i < ends.Count; i++)
                {
                    Assert.InRange(ends[i], start + 1, durations.Length);
                    TimeSpan time = Sum(durations[start..ends[i]]);
                    if (i < ends.Count - 1)
                    {
                        // One test may take longer than the limit; it is a stage of its own.
                        Assert.True(time <= limit || ends[i] == start + 1);
                        // It holds as much as fits.
                        Assert.True(time + durations[ends[i]] > limit);
                    }
                    else if (i > 0)
                    {
                        Assert.InRange(time, overhead, TimeSpan.MaxValue);
                    }

                    start = ends[i];
                    limit = (Sum(durations[..start]) + overhead) * TestStages.Growth;
                }
            },
            iter: 2000);

    private static readonly Gen<Mutant[]> s_mutants = Gen.Select(Gen.OneOf("a.cs", "b.cs", "c.cs"), Gen.OneOf("arith.x", "arith.y", "string.z", "logic.w"), Gen.ULong[0, 3])
        .Array[0, 40]
        .Select(all => all.Select((m, i) => new Mutant
        {
            Id = i + 1,
            Key = new MutantKey(m.Item3),
            MutatorId = m.Item2,
            Description = "x",
            FilePath = m.Item1,
            Location = default,
            OriginalText = "a",
            ReplacementText = "b",
        }).ToArray());

    /// <summary>
    /// In every prefix of the order each source has had its turn: a source with items left has at most one item less
    /// than any other.
    /// </summary>
    private static void Takes_turns(IReadOnlyList<string> sources)
    {
        Dictionary<string, int> total = sources.CountBy(s => s).ToDictionary();
        Dictionary<string, int> taken = total.ToDictionary(t => t.Key, _ => 0);
        foreach (string source in sources)
        {
            taken[source]++;
            int most = taken.Values.Max();
            Assert.All(taken, t => Assert.InRange(t.Value, Math.Min(most - 1, total[t.Key]), most));
        }
    }

    [Fact]
    public void A_budget_is_spread_over_files_and_mutator_groups_whatever_the_order_the_mutants_come_in() =>
        s_mutants.SelectMany(all => Gen.Shuffle(all), (all, shuffled) => (all, shuffled)).Sample(
            t =>
            {
                List<Mutant> spread = MutantBudget.Spread(t.all, m => m);

                Assert.Equal(t.all.Select(m => m.Id), spread.Select(m => m.Id).Order());
                Assert.Equal(spread, MutantBudget.Spread(t.shuffled, m => m));
                Takes_turns([.. spread.Select(m => m.FilePath)]);
                foreach (IGrouping<string, Mutant> file in spread.GroupBy(m => m.FilePath))
                {
                    Takes_turns([.. file.Select(m => MutantBudget.Group(m.MutatorId))]);
                }
            },
            iter: 300);

    [Fact]
    public void A_duration_reads_back_as_it_was_written() =>
        Gen.Frequency((1, Gen.Long[1, 5000]), (2, Gen.Long[1, 400_000_000])).Select(ms => TimeSpan.FromMilliseconds(ms)).Sample(
            duration => MutantBudget.TryParseDuration(MutantBudget.FormatDuration(duration), out TimeSpan read) && read == duration,
            iter: 2000);

    [Fact]
    public void Added_processes_never_pass_the_maximum_or_twice_the_number_and_fall_with_the_load() =>
        Gen.Select(Gen.Int[1, 64], Gen.Int[1, 128], Gen.Double[0, 1], Gen.Double[0, 1]).Sample(
            (current, max, a, b) =>
            {
                int idle = MutantScheduler.WhenIdle(current, max, Math.Min(a, b));
                int busy = MutantScheduler.WhenIdle(current, max, Math.Max(a, b));
                Assert.InRange(idle, current, Math.Max(current, Math.Min(max, 2 * current)));
                Assert.InRange(busy, current, idle);
            },
            iter: 2000);

    [Fact]
    public void The_output_tail_is_the_end_of_everything_written() =>
        Gen.Const(() => (new OutputTail(), new List<string>())).SampleModelBased(
            Gen.Int[0, 150].Operation<OutputTail, List<string>>((tail, lines) => Lines(lines).ForEach(tail.Add), (all, lines) => all.AddRange(Lines(lines))),
            Gen.Const(0).Operation<OutputTail, List<string>>((tail, _) => tail.Add(null), (_, _) => { }),
            equal: (tail, all) => tail.ToString() == string.Join('\n', all.TakeLast(200)));

    private static List<string> Lines(int count) => [.. Enumerable.Range(1, count).Select(i => string.Create(CultureInfo.InvariantCulture, $"{i} of {count}"))];
}
