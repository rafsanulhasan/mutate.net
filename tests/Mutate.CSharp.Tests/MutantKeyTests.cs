namespace MutateNet.CSharp.Tests;

public sealed class MutantKeyTests
{
    private const string Original = """
        public static class C
        {
            public static int A(int a, int b) => a + b;
            public static int B(int a, int b) => a - b;
        }
        """;

    private static Dictionary<string, string> Keys(string source) =>
        TestCompiler.Mutate(source).Mutants
            .Where(m => m.MutatorId == "arith.plus-to-minus")
            .ToDictionary(m => m.MutatorId, m => m.Key.ToString());

    [Fact]
    public void Keys_survive_reformatting_and_edits_to_other_members()
    {
        const string edited = """
            public static class C
            {
                // a new comment and new layout
                public static int A(int a,
                                    int b) =>   a +   b;

                public static int B(int a, int b) => a - b - 1;
            }
            """;
        Dictionary<string, string> before = Keys(Original);
        Dictionary<string, string> after = Keys(edited);
        Assert.Equal(before["arith.plus-to-minus"], after["arith.plus-to-minus"]);
    }

    [Fact]
    public void Keys_change_when_the_member_changes()
    {
        const string edited = """
            public static class C
            {
                public static int A(int a, int b) => a + b + 0;
                public static int B(int a, int b) => a - b;
            }
            """;
        var before = TestCompiler.Mutate(Original).Mutants.Single(m => m.MutatorId == "arith.plus-to-minus").Key;
        var after = TestCompiler.Mutate(edited).Mutants.First(m => m.MutatorId == "arith.plus-to-minus").Key;
        Assert.NotEqual(before, after);
    }

    [Fact]
    public void Keys_are_unique_within_a_file()
    {
        var keys = TestCompiler.Mutate("""
            public static class C
            {
                public static int A(int a, int b) => (a + b) + (a + b);
            }
            """).Mutants.Select(m => m.Key).ToList();
        Assert.Equal(keys.Count, keys.Distinct().Count());
    }
}
