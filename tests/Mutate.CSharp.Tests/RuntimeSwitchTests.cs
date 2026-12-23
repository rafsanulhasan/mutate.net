using System.Reflection;
using System.Runtime.Loader;
using MutateNet.Mtp;

namespace MutateNet.CSharp.Tests;

/// <summary>
/// The runtime switch itself (src/Mutate.Runtime), which holds three mutants in this build. Its state is static, so each
/// test loads a copy of its own.
/// </summary>
public class RuntimeSwitchTests : IDisposable
{
    private const string Namespace = "MutateNet.Runtime.Source.";

    private readonly string _directory = Directory.CreateTempSubdirectory("mutate-switch-").FullName;
    private readonly AssemblyLoadContext _context = new("switch", isCollectible: true);
    private readonly Assembly _assembly;

    public RuntimeSwitchTests()
    {
        _assembly = _context.LoadFromAssemblyPath(Path.Combine(AppContext.BaseDirectory, "Mutate.Runtime.dll"));
        RunnerIsolation.Attach(_assembly);
    }

    public void Dispose()
    {
        _context.Unload();
        GC.SuppressFinalize(this);
        Directory.Delete(_directory, recursive: true);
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

    private Type Control => _assembly.GetType(Namespace + "MutantControl", throwOnError: true)!;

    private bool Is(int id) => (bool)Call("Is", id)!;

    private ControlPage Attach(int mutants)
    {
        var page = ControlPage.Create(Path.Combine(_directory, $"{mutants}.ctl"), mutants);
        Assert.True((bool)Call("AttachControlFile", page.Path)!);
        return page;
    }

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
    public void A_hit_counter_stops_at_the_largest_number()
    {
        string path;
        using (ControlPage page = ControlPage.Create(Path.Combine(_directory, "full.ctl"), 3))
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
            using (ControlPage.Create(Path.Combine(_directory, name), mutants))
            {
            }

            string path = Path.Combine(_directory, name);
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

        Assert.False(Attaches(Path.Combine(_directory, "missing")));
        Assert.False(Attaches(_directory));
        Assert.False(Attaches(Page("magic", 3, magic: 0)));
        Assert.False(Attaches(Page("few", 2)));
        Assert.False(Attaches(Page("empty", 3, length: 0)));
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
    public void Discard_takes_any_value() =>
        Control.GetMethod("Discard")!.MakeGenericMethod(typeof(string)).Invoke(null, ["x"]);

    private static void WriteInt(string path, int offset, int value)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        stream.Position = offset;
        stream.Write(BitConverter.GetBytes(value));
    }

    private static int ReadInt(string path, int offset)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        stream.Position = offset;
        byte[] bytes = new byte[4];
        stream.ReadExactly(bytes);
        return BitConverter.ToInt32(bytes);
    }

    /// <summary>What the switch reads from the environment when it starts. The variables belong to the whole process.</summary>
    [CollectionDefinition(nameof(EnvironmentVariables), DisableParallelization = true)]
    public sealed class EnvironmentVariables;

    [Collection(nameof(EnvironmentVariables))]
    public sealed class Startup : RuntimeSwitchTests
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
            using ControlPage page = ControlPage.Create(Path.Combine(_directory, "start.ctl"), 3);
            page.ActiveMutant = 1;

            With("MUTATE_CONTROL_FILE", page.Path, () => Assert.True((bool)Get("IsAttached")!));

            Assert.True(Is(1));
        }

        [Fact]
        public void An_empty_name_is_no_page() =>
            With("MUTATE_CONTROL_FILE", "", () => Assert.False((bool)Get("IsAttached")!));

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
