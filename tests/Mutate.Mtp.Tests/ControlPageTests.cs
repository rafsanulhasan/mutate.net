namespace MutateNet.Mtp.Tests;

public sealed class ControlPageTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-page-").FullName;

    private string PagePath => Path.Combine(_root, "host.ctl");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    // The file as the runtime in the test host sees it, in 4-byte numbers.
    private int[] Content()
    {
        using var stream = new FileStream(PagePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        byte[] bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return [.. Enumerable.Range(0, bytes.Length / 4).Select(i => BitConverter.ToInt32(bytes, i * 4))];
    }

    private void Write(int index, int value)
    {
        using var stream = new FileStream(PagePath, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        stream.Position = index * 4;
        stream.Write(BitConverter.GetBytes(value));
    }

    [Fact]
    public void A_new_page_replaces_the_file_and_has_no_mutant_active()
    {
        File.WriteAllBytes(PagePath, [.. Enumerable.Repeat((byte)0xFF, 500)]);

        using ControlPage page = ControlPage.Create(PagePath, 2);

        Assert.Equal(PagePath, page.Path);
        Assert.Equal([0x4D555432, 0, 0, 2, 0, 0, 0, 0, 0, 0, 0], Content());
        Assert.Equal(0, page.ActiveMutant);
        Assert.False(page.HitLimitReached);
    }

    [Fact]
    public void A_page_for_no_mutants_has_room_for_the_unused_first_counter()
    {
        using ControlPage page = ControlPage.Create(PagePath, 0);

        Assert.Equal(9, Content().Length);
        Assert.Equal([0], page.ReadHitCounts());
    }

    [Fact]
    public void Activating_a_mutant_starts_a_new_hit_count()
    {
        using ControlPage page = ControlPage.Create(PagePath, 3);
        Write(5, 41);
        Write(6, 1);
        Assert.True(page.HitLimitReached);
        Assert.Equal(41, page.ActiveHits);

        page.Activate(3, hitLimit: 1000);

        Assert.Equal([3, 0, 3, 1000, 0, 0], Content()[1..7]);
        Assert.Equal(3, page.ActiveMutant);
        Assert.Equal(0, page.ActiveHits);
        Assert.False(page.HitLimitReached);
    }

    [Fact]
    public void Watching_starts_every_counter_below_zero_and_ends_with_the_next_mutant()
    {
        using ControlPage page = ControlPage.Create(PagePath, 2);
        page.Activate(1, hitLimit: 1000);

        page.StartWatching([10, 20, 30]);

        Assert.Equal([1, 1, 2, 1000, 0, 0, 1, -10, -20, -30], Content()[1..]);
        Assert.Equal(HitLimitCause.None, page.StopReason);
        Write(6, 3);
        Assert.Equal(HitLimitCause.Watch, page.StopReason);
        page.Activate(2, hitLimit: 5);
        Assert.Equal([2, 0, 2, 5, 0, 0, 0], Content()[1..8]);

        // What the coverage pass records is not a watch.
        page.StartCoverage();
        page.StopWatching();
        Assert.Equal(1, Content()[2]);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(6)]
    public void Pauses_are_flags_that_a_watch_leaves_alone_and_the_next_mutant_clears(int flags)
    {
        using ControlPage page = ControlPage.Create(PagePath, 2);

        page.Activate(1, hitLimit: 1000, (Pauses)flags);
        Content()[7].ShouldBe(flags);
        page.StartWatching([10, 20, 30]);
        Content()[7].ShouldBe(flags | 1);
        page.StopWatching();
        Assert.Multiple(() => Content()[7].ShouldBe(flags), () => Content()[2].ShouldBe(0));
        page.Activate(2, hitLimit: 5);

        Content()[1..8].ShouldBe([2, 0, 2, 5, 0, 0, 0]);
    }

    [Fact]
    public void The_counters_of_the_guards_follow_those_of_the_mutants()
    {
        using ControlPage page = ControlPage.Create(PagePath, 2, 4);
        page.StartCoverage();
        Write(10, 5);
        Write(12, 9);

        Assert.Multiple(
            () => Content()[3].ShouldBe(4),
            () => page.ReadHits().ShouldBe([2]),
            () => page.ReadHitCounts().ShouldBe([0, 0, 5, 0, 9]),
            () => Should.Throw<ArgumentOutOfRangeException>(() => page.ActiveMutant = 3),
            () => Should.Throw<ArgumentOutOfRangeException>(() => ControlPage.Create(PagePath + "2", 2, 1)));

        page.StartWatching([10, 20, 30, 40, 50]);

        Content()[8..].ShouldBe([-10, -20, -30, -40, -50]);
    }

    [Fact]
    public void Coverage_is_what_was_counted_since_it_started()
    {
        using ControlPage page = ControlPage.Create(PagePath, 3);
        foreach (int index in (int[])[8, 9, 10, 11])
        {
            Write(index, 7);
        }

        page.StartCoverage();

        Assert.Equal([1, 3, 0, 0, 0, 0, 0, 0, 0, 0], Content()[2..]);
        Write(9, 5);
        Write(11, 2);
        Assert.Equal([1, 3], page.ReadHits());
        Assert.Equal([1, 3], page.StopCoverage());
        Assert.Equal(0, Content()[2]);
        Assert.Equal([0, 5, 0, 2], page.ReadHitCounts());
    }

    [Fact]
    public void Numbers_out_of_range_are_refused()
    {
        Assert.Throws<ArgumentException>(() => ControlPage.Create("", 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ControlPage.Create(PagePath, -1));
        Assert.False(File.Exists(PagePath));
        using ControlPage page = ControlPage.Create(PagePath, 2);
        page.ActiveMutant = 2;

        Assert.Throws<ArgumentOutOfRangeException>(() => page.ActiveMutant = -1);
        Assert.Throws<ArgumentOutOfRangeException>(() => page.ActiveMutant = 3);
        Assert.Throws<ArgumentOutOfRangeException>(() => page.Activate(1, -1));
        Assert.Equal(2, page.ActiveMutant);
        // Off before anything else, so no hit of the mutant before lands in the new count.
        Assert.Throws<ArgumentOutOfRangeException>(() => page.Activate(3, 1));
        Assert.Equal(0, page.ActiveMutant);
    }

    [Fact]
    public void A_disposed_page_lets_go_of_its_file()
    {
        ControlPage page = ControlPage.Create(PagePath, 2);

        page.Dispose();

        Assert.Throws<ObjectDisposedException>(() => page.ActiveMutant);
        using var alone = new FileStream(PagePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }
}
