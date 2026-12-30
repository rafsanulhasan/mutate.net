using CsCheck;

namespace MutateNet.Core.Tests.Properties;

public sealed class ReportProperties
{
    private static readonly Gen<string> s_text = Gen.Char["ab\"\\/<é\n "].Array[1, 6].Select(c => new string(c));

    private static readonly Gen<MutantStatus> s_status = Gen.OneOf(Enum.GetValues<MutantStatus>());

    // Each mutant's own key: caches and reports find it by that.
    private static readonly Gen<Mutant[]> s_mutants = Gen.Select(s_status, s_text, s_text, s_text.Null(), s_text.Null(), Gen.Int[0, 5].Nullable(), Gen.Bool, Gen.OneOf("a.cs", "b\\c.cs", "b/d.cs"))
        .Array[0, 12]
        .Select(all => all.Select((m, i) =>
        {
            (MutantStatus status, string original, string replacement, string? killer, string? reason, int? covering, bool flag, string file) = m;
            return new Mutant
            {
                Id = i + 1,
                Key = MutantKeyBuilder.Create().Append(i).Build(),
                MutatorId = "arith.plus-to-minus",
                Description = original + " to " + replacement,
                FilePath = file,
                Location = new SourceLocation(i, 1, i, 9, 10 * i, 8),
                OriginalText = original,
                ReplacementText = replacement,
                Status = status,
                KillingTest = status == MutantStatus.Killed ? killer : null,
                StatusReason = reason,
                CoveringTests = covering,
                Static = flag,
                Reused = !flag,
            };
        }).ToArray());

    private static async Task<byte[]> Write(MutationReport report)
    {
        using var stream = new MemoryStream();
        await report.WriteAsync(stream, TestContext.Current.CancellationToken);
        return stream.ToArray();
    }

    [Fact]
    public async Task A_report_reads_back_as_it_was_written()
    {
        CancellationToken cancel = TestContext.Current.CancellationToken;
        await s_mutants.SampleAsync(
            async mutants =>
            {
                MutationReport report = Sample.Report(mutants);
                byte[] written = await Write(report);

                MutationReport? read = await MutationReport.ReadAsync(new MemoryStream(written), cancel);

                Assert.Equal(written, await Write(read!));
                Assert.Equal(report.Score, read!.Score);
                Assert.Equal(
                    mutants.Select(m => (m.Id, m.Key, m.FilePath, m.Location, m.OriginalText, m.ReplacementText, m.Status, m.StatusReason, m.KillingTest, m.CoveringTests, m.Static, m.Reused)),
                    read.Projects.SelectMany(p => p.Files).SelectMany(f => f.Mutants).OrderBy(m => m.Id)
                        .Select(m => (m.Id, m.Key, m.FilePath, m.Location, m.OriginalText, m.ReplacementText, m.Status, m.StatusReason, m.KillingTest, m.CoveringTests, m.Static, m.Reused)));
            },
            iter: 200);
    }

    private static TestCoverage Test(int number) =>
        new("id" + number, "Tests.T" + number, Passed: true, TimeSpan.FromMilliseconds(number), [], Fingerprint: "f" + number);

    private static readonly Gen<(Mutant Mutant, TestCoverage[] Covering)[]> s_verdicts = s_mutants.SelectMany(
        mutants => Gen.Shuffle(Enumerable.Range(1, 5).ToArray(), 1, 5).Array[mutants.Length],
        (mutants, covering) => mutants.Zip(covering, (m, c) => (m, c.Select(Test).ToArray())).ToArray());

    private static ResultCache Record(IEnumerable<(Mutant Mutant, TestCoverage[] Covering)> verdicts)
    {
        ResultCache cache = ResultCache.Empty();
        foreach ((Mutant mutant, TestCoverage[] covering) in verdicts)
        {
            cache.Record(mutant, covering);
        }

        return cache;
    }

    [Fact]
    public void A_result_cache_reads_back_as_it_was_written_whatever_the_order_of_the_verdicts() =>
        s_verdicts.Sample(
            verdicts =>
            {
                Mutant[] mutants = [.. verdicts.Select(v => v.Mutant)];
                byte[] written = Record(verdicts).Write(mutants);

                ResultCache read = ResultCache.Parse(written);

                Assert.Equal(written, read.Write(mutants));
                Assert.Equal(written, Record(verdicts.Reverse()).Write(mutants.Reverse()));
                foreach ((Mutant mutant, TestCoverage[] covering) in verdicts)
                {
                    bool kept = mutant.Status is MutantStatus.Killed or MutantStatus.Survived or MutantStatus.HitLimit or MutantStatus.Timeout;
                    Assert.Equal(kept, read.TryReuse(mutant, [.. covering.Reverse()], out MutantStatus status, out string? killer, out string? reason));
                    if (kept)
                    {
                        Assert.Equal((mutant.Status, mutant.KillingTest, mutant.Status is MutantStatus.HitLimit or MutantStatus.Timeout ? mutant.StatusReason : null), (status, killer, reason));
                    }
                }
            },
            iter: 500);

    // Whole percentages, so scores often fall on a threshold.
    private static readonly Gen<double> s_percent = Gen.Int[0, 100].Select(p => (double)p);

    [Fact]
    public void A_higher_score_is_never_classified_worse_and_never_breaks_what_a_lower_one_passes() =>
        Gen.Select(s_percent, s_percent, s_percent, s_percent, s_percent).Sample(
            (a, b, x, y, broken) =>
            {
                var thresholds = new MutationThresholds(Math.Max(a, b), Math.Min(a, b), broken);
                (double worse, double better) = (Math.Min(x, y), Math.Max(x, y));

                Assert.Null(thresholds.Validate());
                Assert.InRange(Rank(thresholds.Classify(better)), Rank(thresholds.Classify(worse)), 2);
                Assert.False(thresholds.Breaks(better) && !thresholds.Breaks(worse));
                Assert.Equal("good", thresholds.Classify(thresholds.High));
                Assert.NotEqual("danger", thresholds.Classify(thresholds.Low));
                Assert.False(thresholds.Breaks(broken));
            },
            iter: 1000);

    private static int Rank(string? level) => Array.IndexOf(["danger", "warning", "good"], level);
}
