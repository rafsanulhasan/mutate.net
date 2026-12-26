namespace MutateNet.Core.Tests;

/// <summary><see cref="ReadableFile"/>: files that are gone, may not be opened (a folder may not either) or are broken.</summary>
public sealed class ReadableFileTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-readable-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void A_file_that_can_be_read_is_read()
    {
        string path = Path.Combine(_root, "a.xml");
        File.WriteAllText(path, "<a b=\"1\" />");

        Assert.Multiple(
            () => ReadableFile.Text(path).ShouldBe("<a b=\"1\" />"),
            () => ReadableFile.Xml(path)!.Root!.Attribute("b")!.Value.ShouldBe("1"));
    }

    [Fact]
    public void The_encoding_that_the_XML_names_is_used()
    {
        string path = Path.Combine(_root, "a.xml");
        File.WriteAllBytes(path, System.Text.Encoding.Latin1.GetBytes("<?xml version=\"1.0\" encoding=\"iso-8859-1\"?><a>é</a>"));

        ReadableFile.Xml(path)!.Root!.Value.ShouldBe("é");
    }

    [Theory]
    [InlineData("gone")]
    [InlineData("")]
    public void What_cannot_be_read_is_null(string name)
    {
        Assert.Multiple(
            () => ReadableFile.Text(Path.Combine(_root, name)).ShouldBeNull(),
            () => ReadableFile.Xml(Path.Combine(_root, name)).ShouldBeNull());
    }

    [Fact]
    public void Broken_XML_is_null()
    {
        string path = Path.Combine(_root, "a.xml");
        File.WriteAllText(path, "<a>");

        ReadableFile.Xml(path).ShouldBeNull();
    }
}
