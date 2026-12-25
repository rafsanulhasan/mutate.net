using MutateNet.Core;
using System.Reflection;

namespace MutateNet.Tree;

/// <summary>Writes the files a language module carries for the test side.</summary>
public static class TreeResources
{
    /// <summary>Writes the embedded files of an assembly with the given names to a folder, when they differ.</summary>
    public static async Task WriteAsync(Assembly assembly, IEnumerable<string> names, string directory, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentNullException.ThrowIfNull(names);
        await OffContext.Leave();
        Directory.CreateDirectory(directory);
        foreach (string name in names)
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"The resource {name} is missing."));
            string text = await reader.ReadToEndAsync(cancellationToken);
            string path = Path.Combine(directory, name);
            if (!File.Exists(path) || await File.ReadAllTextAsync(path, cancellationToken) != text)
            {
                await File.WriteAllTextAsync(path, text, cancellationToken);
            }
        }
    }
}
