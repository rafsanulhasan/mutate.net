using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.Repositories;

namespace MutateNet.Dashboard;

/// <summary>
/// Keeps the keys that protect the state of open pages in a folder beside the reports. The one of ASP.NET Core writes to
/// the system's temporary folder first, which a container with a read-only file system does not have.
/// </summary>
internal sealed class KeyFolder(string folder) : IXmlRepository
{
    public IReadOnlyCollection<XElement> GetAllElements() =>
        Directory.Exists(folder) ? [.. Directory.EnumerateFiles(folder, "*.xml").Select(file => XElement.Load(file))] : [];

    public void StoreElement(XElement element, string friendlyName)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(folder);
        }
        else
        {
            Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        // Moved into place, so another process never reads half a key.
        string temporary = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
        element.Save(temporary);
        File.Move(temporary, Path.Combine(folder, friendlyName + ".xml"), overwrite: true);
    }
}
