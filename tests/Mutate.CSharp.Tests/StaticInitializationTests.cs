namespace MutateNet.CSharp.Tests;

/// <summary>Mutants in code that runs once per process are flagged so the runner gives them a fresh host.</summary>
public sealed class StaticInitializationTests
{
    private const string Source = """
        using System;
        using System.Runtime.CompilerServices;

        public static class S
        {
            public static readonly int Field = 1 + 2;
            public static int Property { get; } = 3 + 4;
            public static readonly Func<int, int> Lambda = x => x + 5;
            private static int s_fromConstructor;

            static S()
            {
                s_fromConstructor = 6 + 7;
            }

            public static int Method(int a) => a + 8 + s_fromConstructor;

            [ModuleInitializer]
            internal static void Init()
            {
                s_fromConstructor = 13 + 14;
                Func<int, int> later = y => y + 15;
            }
        }

        public sealed class I
        {
            public int Field = 9 + 10;

            public I()
            {
                Field = 11 + 12;
            }
        }
        """;

    [Theory]
    [InlineData("1 + 2", true)]
    [InlineData("3 + 4", true)]
    [InlineData("6 + 7", true)]
    [InlineData("x + 5", false)]
    [InlineData("a + 8", false)]
    [InlineData("9 + 10", false)]
    [InlineData("11 + 12", false)]
    [InlineData("13 + 14", true)]
    [InlineData("y + 15", false)]
    public void Only_static_constructors_static_initializers_and_module_initializers_run_once_per_process(string original, bool once)
    {
        CSharpMutationResult result = TestCompiler.Mutate(Source);

        Assert.All(
            result.Mutants.Where(m => m.OriginalText == original),
            m =>
            {
                Assert.Equal(once, m.RunsOncePerProcess);
                Assert.Equal(once, m.Static);
            });
        Assert.Contains(result.Mutants, m => m.OriginalText == original);
    }
}
