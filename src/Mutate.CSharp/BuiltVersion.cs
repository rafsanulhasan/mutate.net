using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ReflectionMetadata = System.Reflection.Metadata;

namespace MutateNet.CSharp;

/// <summary>
/// Gives the mutated assembly the version of the built one. Packages such as MinVer set the version in a target that does not run
/// in the design-time build which loads the project, so the assembly attributes that the SDK writes then say 1.0.0. A signed
/// assembly of another version than the tests were compiled against is not even loaded.
/// </summary>
internal static class BuiltVersion
{
    private const string Suffix = "Attribute";
    private const string Version = "AssemblyVersion";

    // What the SDK writes and packages change.
    private static readonly string[] s_strings = ["AssemblyFileVersion", "AssemblyInformationalVersion"];

    /// <summary>The compilation with the versions of the assembly at <paramref name="builtPath"/>; as it was when there is none.</summary>
    public static CSharpCompilation Apply(CSharpCompilation compilation, string? builtPath)
    {
        // The file that the SDK writes. A version in the user's own code is in both assemblies.
        if (!File.Exists(builtPath) || compilation.SyntaxTrees.FirstOrDefault(t => t.FilePath.EndsWith(".AssemblyInfo.cs", StringComparison.OrdinalIgnoreCase)) is not { } tree)
        {
            return compilation;
        }

        Dictionary<string, string> built = Read(builtPath);
        SyntaxNode root = tree.GetRoot();
        LiteralExpressionSyntax[] texts =
        [
            .. root.DescendantNodes().OfType<AttributeSyntax>()
                .Where(a => built.ContainsKey(NameOf(a)))
                .Select(a => a.ArgumentList?.Arguments.FirstOrDefault()?.Expression).OfType<LiteralExpressionSyntax>()
                .Where(l => l.Token.ValueText != built[NameOf((AttributeSyntax)l.Parent!.Parent!.Parent!)]),
        ];
        return texts.Length == 0
            ? compilation
            : compilation.ReplaceSyntaxTree(tree, tree.WithRootAndOptions(
                root.ReplaceNodes(texts, (l, _) => l.WithToken(SyntaxFactory.Literal(built[NameOf((AttributeSyntax)l.Parent!.Parent!.Parent!)]))),
                tree.Options));
    }

    /// <summary>The attribute's name without namespace and suffix.</summary>
    private static string NameOf(AttributeSyntax attribute)
    {
        string name = attribute.Name.ToString();
        name = name[(name.LastIndexOf('.') + 1)..];
        return name.EndsWith(Suffix, StringComparison.Ordinal) ? name[..^Suffix.Length] : name;
    }

    private static Dictionary<string, string> Read(string path)
    {
        using var assembly = new PEReader(File.OpenRead(path));
        MetadataReader metadata = assembly.GetMetadataReader();
        AssemblyDefinition definition = metadata.GetAssemblyDefinition();
        var versions = new Dictionary<string, string>(StringComparer.Ordinal) { [Version] = definition.Version.ToString() };
        foreach (ReflectionMetadata.CustomAttribute attribute in definition.GetCustomAttributes().Select(metadata.GetCustomAttribute))
        {
            if (attribute.Constructor.Kind == HandleKind.MemberReference
                && metadata.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent is { Kind: HandleKind.TypeReference } type
                && s_strings.FirstOrDefault(s => metadata.StringComparer.Equals(metadata.GetTypeReference((TypeReferenceHandle)type).Name, s + Suffix)) is { } name)
            {
                BlobReader value = metadata.GetBlobReader(attribute.Value);
                value.ReadUInt16(); // the prolog
                if (value.ReadSerializedString() is { } text)
                {
                    versions[name] = text;
                }
            }
        }

        return versions;
    }
}
