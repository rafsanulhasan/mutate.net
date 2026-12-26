using System.Xml;
using System.Xml.Linq;

namespace MutateNet.Core;

/// <summary>Reads files that may be gone, belong to somebody else or be broken, where that is no reason to stop.</summary>
public static class ReadableFile
{
    /// <summary>The text of a file, or null when it cannot be read.</summary>
    public static string? Text(string path)
    {
        try
        {
            return File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The XML of a file, or null when it cannot be read or is no XML.</summary>
    public static XDocument? Xml(string path)
    {
        try
        {
            return XDocument.Load(path);
        }
        catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
