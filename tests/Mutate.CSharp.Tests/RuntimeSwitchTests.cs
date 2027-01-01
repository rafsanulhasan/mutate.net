using System.Reflection;
using System.Runtime.Loader;
using MutateNet.Mtp;

namespace MutateNet.CSharp.Tests;

/// <summary>
/// A copy of the runtime switch itself (src/Mutate.Runtime), which holds three mutants in this build. Its state is static,
/// so each test loads a copy of its own.
/// </summary>
public abstract class RuntimeCopy : IDisposable
{
    protected const string Namespace = "MutateNet.Runtime.Source.";

    protected string Folder { get; } = Directory.CreateTempSubdirectory("mutate-switch-").FullName;
    private readonly AssemblyLoadContext _context = new("switch", isCollectible: true);
    private readonly Assembly _assembly;

    protected RuntimeCopy()
    {
        _assembly = _context.LoadFromAssemblyPath(Path.Combine(AppContext.BaseDirectory, "Mutate.Runtime.dll"));
        RunnerIsolation.Attach(_assembly);
    }

    public void Dispose()
    {
        _context.Unload();
        GC.SuppressFinalize(this);
        Directory.Delete(Folder, recursive: true);
    }

    protected object? Call(string method, params object?[] arguments)
    {
        try
        {
            return Control.GetMethod(method)!.Invoke(null, arguments);
        }
        catch (TargetInvocationException exception)
        {
            throw exception.InnerException!;
        }
    }

    protected object? Get(string property) => Control.GetProperty(property)!.GetValue(null);

    protected Type Control => Type("MutantControl");

    protected Type Type(string name) => _assembly.GetType(Namespace + name, throwOnError: true)!;

    protected bool Is(int id) => (bool)Call("Is", id)!;

    protected ControlPage Attach(int mutants)
    {
        var page = ControlPage.Create(Path.Combine(Folder, $"{mutants}.ctl"), mutants);
        Assert.True((bool)Call("AttachControlFile", page.Path)!);
        return page;
    }

    protected static void WriteInt(string path, int offset, int value)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        stream.Position = offset;
        stream.Write(BitConverter.GetBytes(value));
    }

    protected static int ReadInt(string path, int offset)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        stream.Position = offset;
        byte[] bytes = new byte[4];
        stream.ReadExactly(bytes);
        return BitConverter.ToInt32(bytes);
    }
}

/// <summary>Which mutant is active, and what is recorded.</summary>
public class RuntimeSwitchTests : RuntimeCopy
{
    [Fact]
    public void Without_a_page_the_switch_keeps_its_own_state()
    {
        Assert.False((bool)Get("IsAttached")!);
        Assert.Equal(0, Get("Active"));
        Assert.False(Is(1));

        Call("SetActive", 2);

        Assert.Equal(2, Get("Active"));
        Assert.True(Is(2));
        Assert.False(Is(1));
        Assert.False(Is(3));
        Assert.Equal(0, Get("ActiveHits"));
    }

    [Fact]
    public void Without_a_page_hits_are_kept_between_start_and_stop()
    {
        Is(1);
        Assert.Equal(Array.Empty<int>(), Call("StopCoverage"));

        Call("StartCoverage");
        Is(1);
        Is(3);
        Is(3);
        Is(4); // not a mutant of this assembly
        Is(-1);
        Is(0);
        Assert.Equal(new[] { 1, 3 }, Call("StopCoverage"));

        Is(2); // recording has stopped
        Assert.Equal(new[] { 1, 3 }, Call("StopCoverage"));
        Call("StartCoverage");
        Is(2);
        Assert.Equal(new[] { 2 }, Call("StopCoverage"));
    }

    [Fact]
    public void An_attached_page_switches_counts_and_records()
    {
        Call("SetActive", 1);
        using ControlPage page = Attach(5);

        Assert.True((bool)Get("IsAttached")!);
        Assert.Equal(0, Get("Active"));
        page.Activate(3, hitLimit: 0);
        Assert.Equal(3, Get("Active"));
        Assert.False(Is(1));
        Assert.Equal(0, Get("ActiveHits"));
        Assert.True(Is(3));
        Assert.True(Is(3));
        Assert.Equal(2, Get("ActiveHits"));
        Assert.Equal(2, page.ActiveHits);
        Call("SetActive", 2);
        Assert.Equal(2, page.ActiveMutant);
        Assert.Equal([], page.ReadHits());

        Call("StartCoverage");
        Is(1);
        Is(1);
        Is(5); // of another assembly that shares the page
        Is(6);
        Is(-1);
        Assert.Equal([0, 2, 0, 0, 0, 1], page.ReadHitCounts());
        Assert.Equal(new[] { 1, 5 }, Call("StopCoverage"));
        Is(4);
        Assert.Equal(new[] { 1, 5 }, Call("StopCoverage"));
        Call("StartCoverage");
        Assert.Equal([0, 0, 0, 0, 0, 0], page.ReadHitCounts());
        Is(5);
        Assert.Equal(new[] { 5 }, Call("StopCoverage"));
    }

    [Fact]
    public void With_pauses_the_active_mutant_still_runs_counts_and_stops_at_its_limit()
    {
        using ControlPage page = Attach(3);
        page.Activate(2, hitLimit: 2, Pauses.AtMutant);

        Assert.Multiple(
            () => Get("Active").ShouldBe(2),
            () => Is(1).ShouldBeFalse(),
            () => Is(2).ShouldBeTrue(),
            () => Is(2).ShouldBeTrue(),
            () => page.ActiveHits.ShouldBe(2));
        Should.Throw<Exception>(() => Is(2)).GetType().FullName.ShouldBe(Namespace + "HitLimitException");
    }

    [Fact]
    public void With_pauses_for_the_original_code_no_mutant_runs_but_its_hits_count()
    {
        using ControlPage page = Attach(3);
        page.Activate(2, hitLimit: 0, Pauses.AtOriginal);

        Assert.Multiple(
            () => Get("Active").ShouldBe(0),
            () => Is(2).ShouldBeFalse(),
            () => ((bool)Call("IsUnrecorded", 2)!).ShouldBeFalse(),
            () => page.ActiveHits.ShouldBe(1));

        page.Activate(2, hitLimit: 0);

        Assert.Multiple(() => Get("Active").ShouldBe(2), () => Is(2).ShouldBeTrue());
    }

    [Theory]
    [InlineData(100_000)]
    [InlineData(100_001)]
    public void Code_that_runs_very_often_is_no_longer_paused_and_gives_the_same(int hit)
    {
        using ControlPage page = Attach(3);
        foreach ((Pauses pauses, bool mutant) in ((Pauses, bool)[])[(Pauses.AtMutant, true), (Pauses.AtOriginal, false)])
        {
            page.Activate(1, hitLimit: 0, pauses);
            WriteInt(page.Path, 20, hit - 1);
            Is(1).ShouldBe(mutant);
            page.ActiveHits.ShouldBe(hit);
        }
    }

    [Fact]
    public void Hits_past_the_limit_throw_every_time_and_flag_the_page()
    {
        using ControlPage page = Attach(3);
        page.Activate(2, hitLimit: 2);

        Assert.True(Is(2));
        Assert.True(Is(2));
        Assert.False(page.HitLimitReached);
        for (int i = 0; i < 2; i++)
        {
            Exception exception = Assert.ThrowsAny<Exception>(() => Is(2));
            Assert.Equal(Namespace + "HitLimitException", exception.GetType().FullName);
            Assert.Equal("mutate.net: the active mutant's code ran more often than its hit limit allows (likely an endless loop). The run stops here.", exception.Message);
            Assert.True(page.HitLimitReached);
            Assert.Equal(2, page.ActiveHits);
        }

        Assert.False(Is(1)); // only the active mutant is limited
    }

    [Fact]
    public void The_exception_has_no_stack_trace_that_a_test_framework_would_report()
    {
        using ControlPage page = Attach(3);
        page.Activate(1, hitLimit: 1);
        Is(1);

        Assert.Equal("", Assert.ThrowsAny<Exception>(() => Is(1)).StackTrace);
    }

    [Fact]
    public void Code_that_calls_itself_is_stopped_before_the_stack_is_full()
    {
        using ControlPage page = Attach(3);
        page.Activate(1, hitLimit: int.MaxValue);
        var isActive = Control.GetMethod("Is")!.CreateDelegate<Func<int, bool>>();
        Exception? thrown = null;
        var thread = new Thread(() => thrown = Record.Exception(() => Recurse(isActive)), 512 * 1024);
        thread.Start();
        thread.Join();

        Assert.Equal(Namespace + "HitLimitException", thrown?.GetType().FullName);
        Assert.True(page.HitLimitReached);
        Assert.Equal(HitLimitCause.Stack, page.StopReason);

        static int Recurse(Func<int, bool> isActive) => isActive(1) ? Recurse(isActive) + 1 : 0;
    }

    [Fact]
    public void Another_mutants_code_past_its_limit_stops_the_run_while_it_is_watched()
    {
        using ControlPage page = Attach(3);
        page.Activate(1, hitLimit: 1000);
        page.StartWatching([10, 10, 3, 10]);
        for (int i = 0; i < 3; i++)
        {
            Assert.False(Is(2));
        }

        Exception exception = Assert.ThrowsAny<Exception>(() => Is(2));
        Assert.Equal(Namespace + "HitLimitException", exception.GetType().FullName);
        Assert.ThrowsAny<Exception>(() => Is(2));
        // The mutant itself cannot go on either, and the first reason stays.
        Assert.ThrowsAny<Exception>(() => Is(1));
        Assert.Equal(HitLimitCause.Watch, page.StopReason);

        // A test that is still in the loop once the mutant is off is stopped too, until the watch ends.
        page.ActiveMutant = 0;
        Assert.ThrowsAny<Exception>(() => Is(2));
        page.StopWatching();
        Assert.False(Is(2));
    }

    [Fact]
    public void Reads_of_a_field_are_recorded_for_all_its_mutants_and_its_initializer_is_not()
    {
        System.Reflection.MethodInfo read = Control.GetMethod("Read")!.MakeGenericMethod(typeof(string));
        Assert.Equal("a", read.Invoke(null, ["a", 1, 2]));
        Call("StartCoverage");
        Assert.Equal("a", read.Invoke(null, ["a", 2, 3]));
        Assert.Equal(new[] { 2, 3 }, Call("StopCoverage"));

        using ControlPage page = Attach(3);
        read.Invoke(null, ["a", 1, 3]);
        Assert.Equal([], page.ReadHits());
        page.StartCoverage();
        read.Invoke(null, ["a", 1, 2]);
        page.ActiveMutant = 3;
        Assert.True((bool)Call("IsUnrecorded", 3)!);
        Assert.False((bool)Call("IsUnrecorded", 2)!);
        Assert.Equal([1, 2], page.StopCoverage());
    }

    [Fact]
    public void A_hit_counter_stops_at_the_largest_number()
    {
        string path;
        using (ControlPage page = ControlPage.Create(Path.Combine(Folder, "full.ctl"), 3))
        {
            path = page.Path;
        }

        WriteInt(path, 32 + (4 * 2), int.MaxValue - 1);
        Assert.True((bool)Call("AttachControlFile", path)!);
        WriteInt(path, 8, 1);
        Is(2);
        Is(2);
        Is(2);

        Assert.Equal(int.MaxValue, ReadInt(path, 32 + (4 * 2)));
    }

    [Fact]
    public void Only_a_page_the_runner_wrote_for_enough_mutants_is_attached()
    {
        string Page(string name, int mutants, int? length = null, int? magic = null, int? count = null)
        {
            using (ControlPage.Create(Path.Combine(Folder, name), mutants))
            {
            }

            string path = Path.Combine(Folder, name);
            if (magic is { } m)
            {
                WriteInt(path, 0, m);
            }

            if (count is { } c)
            {
                WriteInt(path, 12, c);
            }

            if (length is { } l)
            {
                using FileStream stream = File.OpenWrite(path);
                stream.SetLength(l);
            }

            return path;
        }

        bool Attaches(string path) => (bool)Call("AttachControlFile", path)!;

        Assert.False(Attaches(Path.Combine(Folder, "missing")));
        Assert.False(Attaches(Folder));
        Assert.False(Attaches(Page("magic", 3, magic: 0)));
        Assert.False(Attaches(Page("few", 2)));
        Assert.False(Attaches(Page("empty", 3, length: 0)));
        Assert.False(Attaches(Page("cut", 3, length: 4096, count: 2000))); // room for 1,016 counters
        Assert.False((bool)Get("IsAttached")!);
        Assert.True(Attaches(Page("enough", 3)));
        Assert.True((bool)Get("IsAttached")!);

        // A later page that is refused leaves the attached one in place.
        Call("SetActive", 3);
        Assert.False(Attaches(Page("short", 2)));
        Assert.True((bool)Get("IsAttached")!);
        Assert.Equal(3, Get("Active"));
    }

    [Fact]
    public void Nothing_is_written_past_the_counters()
    {
        string path;
        using (ControlPage page = ControlPage.Create(Path.Combine(Folder, "longer.ctl"), 5))
        {
            path = page.Path;
        }

        // The file has room for five mutants, and the runner says that there are four.
        WriteInt(path, 12, 4);
        WriteInt(path, 32 + (4 * 5), 77);
        Assert.True((bool)Call("AttachControlFile", path)!);

        Call("StartCoverage");
        Is(4);
        Is(5);

        Assert.Equal((1, 77), (ReadInt(path, 32 + (4 * 4)), ReadInt(path, 32 + (4 * 5))));
    }

    [Fact]
    public void A_refused_page_is_let_go()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Reads what the process holds from /proc.");
        string path;
        using (ControlPage page = ControlPage.Create(Path.Combine(Folder, "refused.ctl"), 2))
        {
            path = page.Path;
        }

        Assert.False((bool)Call("AttachControlFile", path)!);

        Assert.DoesNotContain(Path.GetFileName(Folder) + "/refused.ctl", File.ReadAllText("/proc/self/maps"), StringComparison.Ordinal);
        Assert.DoesNotContain(Path.GetFileName(Folder) + "/refused.ctl", string.Join('\n', Directory.GetFiles("/proc/self/fd").Select(Target)), StringComparison.Ordinal);

        static string? Target(string descriptor)
        {
            try
            {
                return new FileInfo(descriptor).LinkTarget;
            }
            catch (IOException) // closed since
            {
                return null;
            }
        }
    }

    [Fact]
    public void Discard_takes_any_value() =>
        Control.GetMethod("Discard")!.MakeGenericMethod(typeof(string)).Invoke(null, ["x"]);

    /// <summary>What the switch reads from the environment when it starts. The variables belong to the whole process.</summary>
    [CollectionDefinition(nameof(EnvironmentVariables), DisableParallelization = true)]
    public sealed class EnvironmentVariables;

    [Collection(nameof(EnvironmentVariables))]
    public sealed class Startup : RuntimeCopy
    {
        [Theory]
        [InlineData("2", 2)]
        [InlineData("x", 0)]
        [InlineData(null, 0)]
        public void The_active_mutant_comes_from_the_environment(string? value, int active)
        {
            With("MUTATE_ACTIVE_MUTANT", value, () => Assert.Equal(active, Get("Active")));
            Assert.False((bool)Get("IsAttached")!);
        }

        [Theory]
        [InlineData("1", new[] { 3 })]
        [InlineData("0", new int[0])]
        [InlineData(null, new int[0])]
        public void Coverage_can_be_on_from_the_start(string? value, int[] hits)
        {
            With("MUTATE_CAPTURE_COVERAGE", value, () => Is(3));
            Assert.Equal(hits, Call("StopCoverage"));
        }

        [Fact]
        public void The_page_is_attached_from_the_start()
        {
            using ControlPage page = ControlPage.Create(Path.Combine(Folder, "start.ctl"), 3);
            page.ActiveMutant = 1;

            With("MUTATE_CONTROL_FILE", page.Path, () => Assert.True((bool)Get("IsAttached")!));

            Assert.True(Is(1));
        }

        [Fact]
        public void An_empty_name_is_no_page() =>
            With("MUTATE_CONTROL_FILE", "", () => Assert.False((bool)Get("IsAttached")!));

        [Fact]
        public void Where_no_file_can_be_mapped_the_page_is_in_memory()
        {
            Environment.SetEnvironmentVariable("MUTATE_ACTIVE_MUTANT", "2");
            Environment.SetEnvironmentVariable("MUTATE_HIT_LIMIT", "1");
            try
            {
                With("MUTATE_CONTROL_FILE", "heap", () => Get("IsAttached").ShouldBe(true));
            }
            finally
            {
                Environment.SetEnvironmentVariable("MUTATE_ACTIVE_MUTANT", null);
                Environment.SetEnvironmentVariable("MUTATE_HIT_LIMIT", null);
            }

            Assert.Multiple(
                () => Is(1).ShouldBeFalse(),
                () => Should.NotThrow(() => Is(2)).ShouldBeTrue(),
                () => Should.Throw<Exception>(() => Is(2)).GetType().Name.ShouldBe("HitLimitException"),
                () => Should.NotThrow(() => Call("StartCoverage")),
                () => Is(3).ShouldBeFalse(),
                () => Call("StopCoverage").ShouldBe(new[] { 3 }));
        }

        [Fact]
        public void A_page_in_memory_says_where_it_is_and_begins_empty()
        {
            var output = new MemoryStream();
            Get("Active").ShouldBe(0); // read before the variables are there
            Environment.SetEnvironmentVariable("MUTATE_ACTIVE_MUTANT", "3");
            Environment.SetEnvironmentVariable("MUTATE_HIT_LIMIT", "7");
            Environment.SetEnvironmentVariable("MUTATE_CAPTURE_COVERAGE", "1");
            try
            {
                Control.GetMethod("Allocate", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [output]);
            }
            finally
            {
                Environment.SetEnvironmentVariable("MUTATE_ACTIVE_MUTANT", null);
                Environment.SetEnvironmentVariable("MUTATE_HIT_LIMIT", null);
                Environment.SetEnvironmentVariable("MUTATE_CAPTURE_COVERAGE", null);
            }

            string line = System.Text.Encoding.UTF8.GetString(output.ToArray());
            line.ShouldMatch(@"\A##mutate-page \d+ 4\n\z");
            nint page = nint.Parse(line.Split(' ')[1], System.Globalization.CultureInfo.InvariantCulture);
            int[] numbers = new int[8 + 4];
            System.Runtime.InteropServices.Marshal.Copy(page, numbers, 0, numbers.Length);
            numbers.ShouldBe([0x4D555432, 3, 1, 3, 7, 0, 0, 0, 0, 0, 0, 0]);
        }

        private static void With(string variable, string? value, Action run)
        {
            string? before = Environment.GetEnvironmentVariable(variable);
            Environment.SetEnvironmentVariable(variable, value);
            try
            {
                run();
            }
            finally
            {
                Environment.SetEnvironmentVariable(variable, before);
            }
        }
    }
}
