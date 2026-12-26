namespace MutateNet.Mtp.Tests;

public sealed class XunitThreadsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-threads-").FullName;

    private string Application => Path.Combine(_root, "Shop.Tests.dll");

    private string Shared => Path.Combine(_root, "xunit.runner.json");

    private string Own => Path.Combine(_root, "Shop.Tests.xunit.runner.json");

    public XunitThreadsTests() => Compile("");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Compile(string attribute) => StandIns.Compile(Application, attribute + """

        public class CollectionBehaviorAttribute : System.Attribute
        {
            public int MaxParallelThreads { get; set; }
            public bool DisableTestParallelization { get; set; }
        }
        """);

    [Theory]
    [InlineData(4, 4, 1)]
    [InlineData(4, 8, 1)]
    [InlineData(8, 3, 3)]
    [InlineData(8, 1, 8)]
    public void Together_the_hosts_have_a_thread_for_each_core(int cores, int hosts, int threads) =>
        XunitThreads.For(cores, hosts).ShouldBe(threads);

    [Fact]
    public void A_project_without_settings_gets_a_file()
    {
        XunitThreads.Limit(Application, 1).ShouldBeTrue();

        File.ReadAllText(Shared).ShouldBe("""{"maxParallelThreads":1}""");
        File.Exists(Own).ShouldBeFalse();
    }

    [Fact]
    public void Other_settings_stay()
    {
        File.WriteAllText(Shared, """
            {
              // Long names.
              "methodDisplay": "method",
            }
            """);

        XunitThreads.Limit(Application, 2).ShouldBeTrue();

        File.ReadAllText(Shared).ShouldBe("""{"methodDisplay":"method","maxParallelThreads":2}""");
    }

    [Fact]
    public void The_projects_own_file_is_the_one_xUnit_reads()
    {
        File.WriteAllText(Shared, "{}");
        File.WriteAllText(Own, "{}");

        XunitThreads.Limit(Application, 1).ShouldBeTrue();

        File.ReadAllText(Shared).ShouldBe("{}");
        File.ReadAllText(Own).ShouldBe("""{"maxParallelThreads":1}""");
    }

    [Theory]
    [InlineData("""{"MaxParallelThreads": 3}""")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("not json")]
    public void A_limit_of_the_project_and_settings_that_cannot_be_read_stay(string settings)
    {
        File.WriteAllText(Shared, settings);

        XunitThreads.Limit(Application, 1).ShouldBeFalse();

        File.ReadAllText(Shared).ShouldBe(settings);
    }

    [Theory]
    [InlineData("[assembly: CollectionBehavior(MaxParallelThreads = 2)]", false)]
    [InlineData("[assembly: CollectionBehavior(DisableTestParallelization = true)]", true)]
    public void A_limit_in_an_attribute_stays(string attribute, bool limited)
    {
        Compile(attribute);

        XunitThreads.Limit(Application, 1).ShouldBe(limited);

        File.Exists(Shared).ShouldBe(limited);
    }

    [Fact]
    public void A_file_that_is_no_assembly_changes_nothing()
    {
        File.WriteAllText(Application, "no assembly");

        XunitThreads.Limit(Application, 1).ShouldBeFalse();

        File.Exists(Shared).ShouldBeFalse();
    }
}
