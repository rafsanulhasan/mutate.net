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

        Assert.Equal("<a b=\"1\" />", ReadableFile.Text(path));
        Assert.Equal("1", ReadableFile.Xml(path)!.Root!.Attribute("b")!.Value);
    }

    [Fact]
    public void The_encoding_that_the_XML_names_is_used()
    {
        string path = Path.Combine(_root, "a.xml");
        File.WriteAllBytes(path, System.Text.Encoding.Latin1.GetBytes("<?xml version=\"1.0\" encoding=\"iso-8859-1\"?><a>é</a>"));

        Assert.Equal("é", ReadableFile.Xml(path)!.Root!.Value);
    }

    [Theory]
    [InlineData("gone")]
    [InlineData("")]
    public void What_cannot_be_read_is_null(string name)
    {
        Assert.Null(ReadableFile.Text(Path.Combine(_root, name)));
        Assert.Null(ReadableFile.Xml(Path.Combine(_root, name)));
    }

    [Fact]
    public void Broken_XML_is_null()
    {
        string path = Path.Combine(_root, "a.xml");
        File.WriteAllText(path, "<a>");

        Assert.Null(ReadableFile.Xml(path));
    }
}
