using System.Diagnostics.CodeAnalysis;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.Versioning;

namespace MutateNet.Core;

/// <summary>What a target framework is of.</summary>
public enum FrameworkKind
{
    /// <summary>.NET 5 and later, and .NET Core.</summary>
    Net,

    /// <summary>.NET Framework, which only Windows runs.</summary>
    NetFramework,

    /// <summary>.NET Standard, for libraries only.</summary>
    NetStandard,
}

/// <summary>A target framework as project files name it, such as <c>net11.0</c>, <c>net11.0-android37.0</c>, <c>net481</c> or <c>netstandard2.0</c>.</summary>
/// <param name="Kind">.NET, .NET Framework or .NET Standard.</param>
/// <param name="Version">The framework's version.</param>
/// <param name="Platform">The platform in lower case, such as <c>android</c> or <c>browser</c>; empty for none.</param>
/// <param name="PlatformVersion">The platform's version, when the name has one.</param>
public sealed record TargetFramework(FrameworkKind Kind, Version Version, string Platform = "", Version? PlatformVersion = null)
{
    private const string NetStandard = "netstandard";
    private const string NetCoreApp = "netcoreapp";
    private const string Net = "net";

    /// <summary>True when it is tied to one operating system or to the browser.</summary>
    public bool HasPlatform => Platform.Length > 0;

    /// <summary>Reads a name; false when it is not one this tool knows.</summary>
    public static bool TryParse(string? name, [NotNullWhen(true)] out TargetFramework? framework)
    {
        framework = null;
        if (name is null)
        {
            return false;
        }

        string text = name.Trim().ToLowerInvariant();
        string platform = "";
        if (text.IndexOf('-', StringComparison.Ordinal) is > 0 and int dash)
        {
            (text, platform) = (text[..dash], text[(dash + 1)..]);
        }

        (FrameworkKind Kind, string Number)? known = text switch
        {
            _ when text.StartsWith(NetStandard, StringComparison.Ordinal) => (FrameworkKind.NetStandard, text[NetStandard.Length..]),
            _ when text.StartsWith(NetCoreApp, StringComparison.Ordinal) => (FrameworkKind.Net, text[NetCoreApp.Length..]),
            _ when text.StartsWith(Net, StringComparison.Ordinal) && text.Contains('.', StringComparison.Ordinal) => (FrameworkKind.Net, text[Net.Length..]),
            // net48 and net481: one digit for each part.
            _ when text.StartsWith(Net, StringComparison.Ordinal) => (FrameworkKind.NetFramework, string.Join('.', text[Net.Length..].ToCharArray())),
            _ => null,
        };
        if (known is not var (kind, number) || !Version.TryParse(number, out Version? version))
        {
            return false;
        }

        int digits = platform.AsSpan().IndexOfAnyInRange('0', '9');
        Version? platformVersion = null;
        if (digits >= 0)
        {
            string text2 = platform[digits..];
            platform = platform[..digits];
            if (!Version.TryParse(text2.Contains('.', StringComparison.Ordinal) ? text2 : text2 + ".0", out platformVersion))
            {
                return false;
            }
        }

        framework = new TargetFramework(kind, version, platform, platformVersion);
        return true;
    }

    /// <summary>The framework an assembly was compiled for; null when it does not say or cannot be read.</summary>
    public static TargetFramework? OfAssembly(string path)
    {
        try
        {
            using var assembly = new PEReader(File.OpenRead(path));
            MetadataReader metadata = assembly.GetMetadataReader();
            string? framework = null;
            string? platform = null;
            foreach (CustomAttribute attribute in metadata.GetAssemblyDefinition().GetCustomAttributes().Select(metadata.GetCustomAttribute))
            {
                if (attribute.Constructor.Kind != HandleKind.MemberReference
                    || metadata.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent is not { Kind: HandleKind.TypeReference } parent)
                {
                    continue;
                }

                string type = metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)parent).Name);
                if (type is nameof(TargetFrameworkAttribute) or nameof(TargetPlatformAttribute))
                {
                    BlobReader value = metadata.GetBlobReader(attribute.Value);
                    value.ReadUInt16(); // the prolog
                    string? argument = value.ReadSerializedString();
                    (framework, platform) = type == nameof(TargetFrameworkAttribute) ? (argument, platform) : (framework, argument);
                }
            }

            // Without one the name is refused, as any other that says nothing.
            return FromAttributes(new FrameworkName(framework!), platform);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or BadImageFormatException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// True when <paramref name="built"/> is what a project builds for this framework: the platform's version is
    /// compared only when this name has one, since the SDK fills it in.
    /// </summary>
    public bool Matches(TargetFramework built)
    {
        ArgumentNullException.ThrowIfNull(built);
        return Kind == built.Kind && Normal(Version) == Normal(built.Version) && Platform == built.Platform
            && (PlatformVersion is null || built.PlatformVersion is null || Normal(PlatformVersion) == Normal(built.PlatformVersion));
    }

    /// <summary>The name as project files write it.</summary>
    public override string ToString() => Kind switch
    {
        FrameworkKind.NetFramework => Net + Version.ToString().Replace(".", "", StringComparison.Ordinal),
        FrameworkKind.NetStandard => NetStandard + Version.ToString(2),
        _ => (Version.Major < 5 ? NetCoreApp : Net) + Version.ToString(2),
    } + (HasPlatform ? "-" + Platform + PlatformVersion : "");

    private static TargetFramework FromAttributes(FrameworkName name, string? platform)
    {
        FrameworkKind kind = name.Identifier switch
        {
            ".NETCoreApp" => FrameworkKind.Net,
            ".NETFramework" => FrameworkKind.NetFramework,
            ".NETStandard" => FrameworkKind.NetStandard,
            _ => throw new InvalidOperationException(),
        };
        var framework = new TargetFramework(kind, name.Version);
        return TryParse("net5.0-" + platform, out TargetFramework? withPlatform)
            ? framework with { Platform = withPlatform.Platform, PlatformVersion = withPlatform.PlatformVersion }
            : framework;
    }

    private static (int, int, int, int) Normal(Version version) => (version.Major, version.Minor, Math.Max(version.Build, 0), Math.Max(version.Revision, 0));
}
