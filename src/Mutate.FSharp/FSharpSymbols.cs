using FSharp.Compiler.CodeAnalysis;
using FSharp.Compiler.Symbols;
using Microsoft.FSharp.Core;
using Range = FSharp.Compiler.Text.Range;

namespace MutateNet.FSharp;

/// <summary>
/// What the names in the project mean, from the F# type checker: which function or method an identifier is, and the
/// types it was used at. The checker reports each use with the range of the name, so uses are found by where the name ends.
/// </summary>
internal sealed class FSharpSymbols
{
    /// <summary>Knows nothing: what is used when the project could not be type-checked.</summary>
    public static readonly FSharpSymbols None = new([]);

    private readonly Dictionary<(string File, int Line, int Column), List<FSharpFunctionUse>> _uses = [];
    private readonly Dictionary<(string File, int Line, int Column), List<string>> _documentationIds = [];

    public FSharpSymbols(IEnumerable<FSharpSymbolUse> uses)
    {
        foreach (FSharpSymbolUse use in uses)
        {
            if (use.IsFromDefinition && DocumentationId(use.Symbol) is { Length: > 0 } id)
            {
                var place = (use.Range.FileName, use.Range.EndLine, use.Range.EndColumn);
                if (!_documentationIds.TryGetValue(place, out List<string>? ids))
                {
                    _documentationIds[place] = ids = [];
                }

                ids.Add(id);
            }

            if (use.Symbol is FSharpMemberOrFunctionOrValue member && FSharpFunctionUse.NameOf(member) is { } name)
            {
                Range range = use.Range;
                var key = (range.FileName, range.EndLine, range.EndColumn);
                if (!_uses.TryGetValue(key, out List<FSharpFunctionUse>? list))
                {
                    _uses[key] = list = [];
                }

                list.Add(new FSharpFunctionUse(member, use, name));
            }
        }
    }

    /// <summary>The function, method, property or value used by the name that ends where <paramref name="name"/> does.</summary>
    public FSharpFunctionUse? Function(Range name) => Find(name, use => !use.Use.IsFromDefinition);

    /// <summary>
    /// The function, method or value whose definition has the name <paramref name="name"/>. A property's getter and setter
    /// share it, and have different types.
    /// </summary>
    public FSharpFunctionUse? Definition(Range name, bool setter) =>
        Find(name, use => use.Use.IsFromDefinition && use.Member.IsPropertySetterMethod == setter);

    /// <summary>True when the name is a property (set in a constructor call, <c>T(Name = "x")</c>).</summary>
    public bool IsProperty(Range name) => Function(name) is { Member.IsProperty: true } or { Member.IsPropertySetterMethod: true };

    /// <summary>The ids that .NET's XML documentation gives to what is defined with the name, such as <c>T:Bank.Domain.Money</c>.</summary>
    public IReadOnlyList<string> DocumentationIds(Range name) => _documentationIds.GetValueOrDefault((name.FileName, name.EndLine, name.EndColumn), []);

    private static string? DocumentationId(FSharpSymbol symbol) => symbol switch
    {
        FSharpEntity entity => entity.XmlDocSig,
        FSharpMemberOrFunctionOrValue { IsModuleValueOrMember: true } member => member.XmlDocSig,
        _ => null,
    };

    private FSharpFunctionUse? Find(Range name, Func<FSharpFunctionUse, bool> wanted) =>
        _uses.TryGetValue((name.FileName, name.EndLine, name.EndColumn), out List<FSharpFunctionUse>? uses)
            ? uses.FirstOrDefault(wanted)
            : null;
}

/// <summary>One use of a function, method, property or value.</summary>
/// <param name="Member">What is used.</param>
/// <param name="Use">Where, and at which types.</param>
/// <param name="FullName">The full name, such as <c>System.String.Trim</c> or <c>Microsoft.FSharp.Collections.List.head</c>.</param>
internal sealed record FSharpFunctionUse(FSharpMemberOrFunctionOrValue Member, FSharpSymbolUse Use, string FullName)
{
    /// <summary>The parameters of a method (its first group).</summary>
    public IReadOnlyList<FSharpParameter> Parameters => [.. Member.CurriedParameterGroups.Take(1).SelectMany(g => g)];

    /// <summary>The type a generic parameter has at this use, or null.</summary>
    public FSharpType? TypeArgument(int index) =>
        Use.GenericArguments is { } arguments && index < arguments.Length ? FSharpTypes.Strip(arguments[index].Item2) : null;

    /// <summary>The type of the value after <paramref name="arguments"/> curried arguments, or null when it is not known.</summary>
    public FSharpType? ReturnType(int arguments) => Try(() =>
    {
        FSharpType type = FSharpTypes.Strip(Member.FullType);
        for (int i = 0; i < arguments; i++)
        {
            type = FSharpTypes.Strip(type.GenericArguments[1]);
        }

        return type;
    });

    /// <summary>
    /// True when another overload takes exactly these parameters without the one at <paramref name="removed"/>.
    /// </summary>
    public bool HasOverloadWithout(int removed)
    {
        string[] wanted = [.. Parameters.Where((_, i) => i != removed).Select(p => p.Type.ToString())];
        // GetOverloads leaves some out (Int32.ToString has only itself), so the type's own members are read.
        IList<FSharpMemberOrFunctionOrValue>? members = Try(() => Member.DeclaringEntity?.Value.MembersFunctionsAndValues);
        return members?.Any(o =>
            o.CompiledName == Member.CompiledName
            && o.IsInstanceMember == Member.IsInstanceMember
            && o.CurriedParameterGroups.SelectMany(g => g).Select(p => p.Type.ToString()).SequenceEqual(wanted, StringComparer.Ordinal)) == true;
    }

    /// <summary>The full name, or null when the checker does not know it.</summary>
    public static string? NameOf(FSharpMemberOrFunctionOrValue member) => Try(() => member.FullName);

    /// <summary>The checker throws on symbols from assemblies it could not resolve: treat those as unknown.</summary>
    internal static T? Try<T>(Func<T?> read)
        where T : class
    {
        try
        {
            return read();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }
}

/// <summary>Questions about F# types.</summary>
internal static class FSharpTypes
{
    private static readonly HashSet<string> s_numbers = new(StringComparer.Ordinal)
    {
        "System.Int32", "System.Int64", "System.Int16", "System.SByte", "System.Byte", "System.UInt16", "System.UInt32", "System.UInt64",
        "System.Single", "System.Double", "System.Decimal", "System.IntPtr", "System.UIntPtr",
    };

    private static readonly HashSet<string> s_ordered = new(StringComparer.Ordinal)
    {
        "System.Char", "System.DateTime", "System.DateTimeOffset", "System.DateOnly", "System.TimeOnly", "System.TimeSpan",
    };

    /// <summary>The type behind its abbreviations (<c>int</c> is <c>System.Int32</c>).</summary>
    public static FSharpType Strip(FSharpType type) => type.StripAbbreviations();

    /// <summary>The .NET full name of a type's definition, such as <c>System.Int32</c>; null for tuples, functions and type parameters.</summary>
    public static string? Name(FSharpType? type) =>
        type is { HasTypeDefinition: true } && type.TypeDefinition.TryFullName is { } name ? name.Value.Split('`')[0] : null;

    /// <summary>True for string.</summary>
    public static bool IsString(FSharpType? type) => Name(type) == "System.String";

    /// <summary>True for the built-in number types, without units of measure.</summary>
    public static bool IsNumber(FSharpType? type) => Name(type) is { } name && s_numbers.Contains(name) && !HasMeasure(type);

    /// <summary>True for a number with a unit of measure (<c>float&lt;m&gt;</c>), whose products and quotients have other types.</summary>
    public static bool HasMeasure(FSharpType? type) => type is { HasTypeDefinition: true } && type.GenericArguments.Any(a => a.IsMeasureType);

    /// <summary>True for types whose values have a natural order worth testing: numbers, characters, dates, times and enums.</summary>
    public static bool IsOrdered(FSharpType? type) => IsNumber(type) || (Name(type) is { } name && s_ordered.Contains(name)) || type is { HasTypeDefinition: true, TypeDefinition.IsEnum: true };

    /// <summary>True for unit.</summary>
    public static bool IsUnit(FSharpType? type) => Name(type) == "Microsoft.FSharp.Core.Unit";
}
