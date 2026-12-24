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
        Directory.CreateDirectory(directory);
        foreach (string name in names)
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"The resource {name} is missing."));
            string text = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            string path = Path.Combine(directory, name);
            if (!File.Exists(path) || await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false) != text)
            {
                await File.WriteAllTextAsync(path, text, cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
