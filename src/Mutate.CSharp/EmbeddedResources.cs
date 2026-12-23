using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Microsoft.CodeAnalysis;

namespace MutateNet.CSharp;

/// <summary>
/// The resources embedded in a project's assembly. The compiler inputs the workspace gives do not have them, so they
/// come from the assembly the build wrote, and the mutated one gets them too: code that reads its own resources must
/// find them.
/// </summary>
internal static class EmbeddedResources
{
    /// <summary>The embedded resources of an assembly; none when it does not exist.</summary>
    public static IReadOnlyList<ResourceDescription> Read(string? assemblyPath)
    {
        if (!File.Exists(assemblyPath))
        {
            return [];
        }

        using var assembly = new PEReader(File.OpenRead(assemblyPath));
        MetadataReader metadata = assembly.GetMetadataReader();
        int start = assembly.PEHeaders.CorHeader!.ResourcesDirectory.RelativeVirtualAddress;
        var resources = new List<ResourceDescription>();
        foreach (ManifestResource resource in metadata.ManifestResources.Select(metadata.GetManifestResource).Where(r => r.Implementation.IsNil))
        {
            // The data starts with its length.
            BlobReader data = assembly.GetSectionData(start + (int)resource.Offset).GetReader();
            byte[] bytes = data.ReadBytes(data.ReadInt32());
            resources.Add(new ResourceDescription(metadata.GetString(resource.Name), () => new MemoryStream(bytes), resource.Attributes.HasFlag(ManifestResourceAttributes.Public)));
        }

        return resources;
    }
}
