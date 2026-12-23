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

    [Fact]
    public void Only_lines_inside_a_class_have_a_fingerprint()
    {
        const string source = "using System;\n\npublic class A\n{\n    public class B\n    {\n        void M() { }\n    }\n\n    void N() { }\n}\n";
        string path = Path.Combine(_directory, "Lines.cs");
        File.WriteAllText(path, source);
        var fingerprints = new TestFingerprints();

        Assert.Null(fingerprints.Compute(path, 0));
        Assert.Null(fingerprints.Compute(path, 1));
        string outer = fingerprints.Compute(path, 10)!;
        string inner = fingerprints.Compute(path, 7)!;
        Assert.NotEqual(outer, inner);
        Assert.Equal(outer, fingerprints.Compute(path, 3));
        Assert.Equal(outer, fingerprints.Compute(path, 11));
        Assert.Equal(inner, fingerprints.Compute(path, 5));
        Assert.Null(fingerprints.Compute(path, 12));
        Assert.Null(fingerprints.Compute(path, 13));
    }

    [Theory]
    [InlineData("Tests.fs")]
    [InlineData("Tests.FS")]
    [InlineData("Tests.razor")]
    public void A_file_without_csharp_classes_is_one_fingerprint(string name)
    {
        string path = Path.Combine(_directory, name);
        string Of(string text, int line)
        {
            File.WriteAllText(path, text);
            return new TestFingerprints().Compute(path, line)!;
        }

        string original = Of("one\ntwo\n", 1);
        Assert.Equal(original, Of("one\ntwo\n", 2));
        Assert.Equal(original, Of("one\r\ntwo\r\n", 1));
        Assert.NotEqual(original, Of("one\ntwo!\n", 1));
        Assert.NotEqual(original, Of("onetwo\n", 1));
        File.Delete(path);
        Assert.Null(new TestFingerprints().Compute(path, 1));
    }

    [Fact]
    public void A_file_is_read_once()
    {
        string path = Path.Combine(_directory, "Once.cs");
        File.WriteAllText(path, "class A { }");
        var fingerprints = new TestFingerprints();
        string? first = fingerprints.Compute(path, 1);
        File.WriteAllText(path, "class B { }");

        Assert.NotNull(first);
        Assert.Equal(first, fingerprints.Compute(path, 1));
        Assert.NotEqual(first, new TestFingerprints().Compute(path, 1));
    }
}
