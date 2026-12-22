using System.Collections.Concurrent;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using MutateNet.Core;

namespace MutateNet.CSharp;

/// <summary>
/// Fingerprints a C# test by the tokens of the class that declares it (trivia ignored), so reformatting or
/// editing comments keeps the fingerprint, while a change to the test, its data, or a helper in the same class
/// changes it. Helpers in other files are not seen: the result cache documents that limit. An F# or Razor test file is
/// fingerprinted as a whole, so any change to it changes the fingerprint of every test in it.
/// </summary>
public sealed class TestFingerprints
{
    private readonly ConcurrentDictionary<string, SyntaxTree?> _trees = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, string?> _files = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The fingerprint of the test declared at <paramref name="line"/> (1-based) of <paramref name="filePath"/>,
    /// or null when the file is missing or no class encloses that line.
    /// </summary>
    public string? Compute(string? filePath, int? line)
    {
        if (filePath is null || line is null || line < 1)
        {
            return null;
        }

        if (filePath.EndsWith(".fs", StringComparison.OrdinalIgnoreCase) || filePath.EndsWith(".razor", StringComparison.OrdinalIgnoreCase))
        {
            // F#, or a bUnit test written in Razor: no C# syntax to narrow it to a class, so the whole file's text (line endings ignored) stands in.
            return _files.GetOrAdd(filePath, static path => File.Exists(path) ? FileFingerprint(File.ReadAllText(path)) : null);
        }

        SyntaxTree? tree = _trees.GetOrAdd(filePath, static path =>
            File.Exists(path) ? CSharpSyntaxTree.ParseText(File.ReadAllText(path), CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview), path) : null);
        if (tree is null)
        {
            return null;
        }

        SourceText text = tree.GetText();
        if (line > text.Lines.Count)
        {
            return null;
        }

        TextLine target = text.Lines[line.Value - 1];
        SyntaxNode root = tree.GetRoot();
        // The reported line may be the attribute line or the signature; any node on it leads to the class.
        SyntaxToken token = root.FindToken(target.Start + Math.Max(0, target.ToString().Length - target.ToString().TrimStart().Length));
        TypeDeclarationSyntax? type = token.Parent?.AncestorsAndSelf().OfType<TypeDeclarationSyntax>().FirstOrDefault();
        if (type is null)
        {
            return null;
        }

        MutantKeyBuilder hash = MutantKeyBuilder.Create();
        foreach (SyntaxToken t in type.DescendantTokens())
        {
            hash.Append(t.Text);
        }

        return hash.Build().ToString();
    }

    private static string FileFingerprint(string text)
    {
        MutantKeyBuilder hash = MutantKeyBuilder.Create();
        foreach (string line in text.Split('\n'))
        {
            hash.Append(line.TrimEnd('\r'));
        }

        return hash.Build().ToString();
    }
}
