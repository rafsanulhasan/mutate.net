namespace MutateNet.CSharp.Tests;

public sealed class TestFingerprintsTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("mutate-fp-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private string Fingerprint(string source, int line)
    {
        string path = Path.Combine(_directory, Guid.NewGuid().ToString("N") + ".cs");
        File.WriteAllText(path, source);
        return new TestFingerprints().Compute(path, line)!;
    }

    private const string Tests = """
        public class CalcTests
        {
            [Fact]
            public void Adds() => Assert.Equal(5, Calc.Add(2, 3));
        }

        public class OtherTests
        {
            [Fact]
            public void Other() => Assert.True(true);
        }
        """;

    [Fact]
    public void Formatting_and_comments_keep_the_fingerprint_but_a_change_to_the_class_does_not()
    {
        string original = Fingerprint(Tests, 3);

        Assert.Equal(original, Fingerprint(Tests, 4));
        Assert.Equal(original, Fingerprint(Tests.Replace("Assert.Equal(5, Calc.Add(2, 3));", "Assert.Equal( 5,Calc.Add(2,3) ); // sum"), 3));
        Assert.NotEqual(original, Fingerprint(Tests.Replace("Equal(5", "Equal(6"), 3));
        Assert.Equal(Fingerprint(Tests, 9), Fingerprint(Tests.Replace("Equal(5", "Equal(6"), 9));
    }

    [Fact]
    public void Unknown_files_and_lines_have_no_fingerprint()
    {
        var fingerprints = new TestFingerprints();

        Assert.Null(fingerprints.Compute(Path.Combine(_directory, "missing.cs"), 1));
        Assert.Null(fingerprints.Compute(null, 1));
        Assert.Null(new TestFingerprints().Compute(Path.Combine(_directory, "x.cs"), null));
    }
}
