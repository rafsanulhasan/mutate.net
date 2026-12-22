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

    private readonly Dictionary<(string File, int Line, int Column), List<FSharpSymbolUse>> _uses = [];

    public FSharpSymbols(IEnumerable<FSharpSymbolUse> uses)
    {
        foreach (FSharpSymbolUse use in uses)
        {
            if (use.Symbol is not (FSharpMemberOrFunctionOrValue or FSharpParameter or FSharpField))
            {
                continue;
            }

            Range range = use.Range;
            var key = (range.FileName, range.EndLine, range.EndColumn);
            if (!_uses.TryGetValue(key, out List<FSharpSymbolUse>? list))
            {
                _uses[key] = list = [];
            }

            list.Add(use);
        }
    }

    /// <summary>True when the project was type-checked.</summary>
    public bool Known => _uses.Count > 0;

    /// <summary>The function, method, property or value used by the name that ends where <paramref name="name"/> does.</summary>
    public FSharpFunctionUse? Function(Range name) => Find(name, definition: false);

    /// <summary>The function, method or value whose definition has the name <paramref name="name"/>.</summary>
    public FSharpFunctionUse? Definition(Range name) => Find(name, definition: true);

    /// <summary>True when the name is a property (set in a constructor call, <c>T(Name = "x")</c>).</summary>
    public bool IsProperty(Range name) => Function(name) is { Member.IsProperty: true } or { Member.IsPropertySetterMethod: true };

    private FSharpFunctionUse? Find(Range name, bool definition)
    {
        if (!_uses.TryGetValue((name.FileName, name.EndLine, name.EndColumn), out List<FSharpSymbolUse>? uses))
        {
            return null;
        }

        foreach (FSharpSymbolUse use in uses)
        {
            if (use.IsFromDefinition == definition && use.Symbol is FSharpMemberOrFunctionOrValue member)
            {
                return new FSharpFunctionUse(member, use);
            }
        }

        return null;
    }
}

/// <summary>One use of a function, method, property or value.</summary>
internal sealed record FSharpFunctionUse(FSharpMemberOrFunctionOrValue Member, FSharpSymbolUse Use)
{
    /// <summary>The full name, such as <c>System.String.Trim</c> or <c>Microsoft.FSharp.Collections.List.head</c>; empty when it has none.</summary>
    public string FullName { get; } = NameOf(Member);

    /// <summary>The parameters of a method (its first group).</summary>
    public IList<FSharpParameter> Parameters => Try(() => Member.CurriedParameterGroups is { Count: > 0 } groups ? groups[0] : null) ?? [];

    /// <summary>The type a generic parameter has at this use, or null.</summary>
    public FSharpType? TypeArgument(int index) =>
        Use.GenericArguments is { } arguments && index < arguments.Length ? FSharpTypes.Strip(arguments[index].Item2) : null;

    /// <summary>The type of the value after <paramref name="arguments"/> curried arguments, or null when it is not known.</summary>
    public FSharpType? ReturnType(int arguments) => Try(() =>
    {
        if (Member.IsMember)
        {
            return FSharpTypes.Strip(Member.ReturnParameter.Type);
        }

        FSharpType type = FSharpTypes.Strip(Member.FullType);
        for (int i = 0; i < arguments; i++)
        {
            if (!type.IsFunctionType)
            {
                return null;
            }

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
            && (o.CurriedParameterGroups is { Count: > 0 } groups ? groups[0] : []).Select(p => p.Type.ToString()).SequenceEqual(wanted, StringComparer.Ordinal)) == true;
    }

    private static string NameOf(FSharpMemberOrFunctionOrValue member) => Try(() => member.FullName) ?? "";

    /// <summary>The checker throws on symbols from assemblies it could not resolve: treat those as unknown.</summary>
    private static T? Try<T>(Func<T?> read)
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

    /// <summary>The .NET full name of a type's definition, such as <c>System.Int32</c>; empty for tuples, functions and type parameters.</summary>
    public static string Name(FSharpType? type) =>
        type is { HasTypeDefinition: true } && type.TypeDefinition.TryFullName is { } name ? WithoutArity(name.Value) : "";

    /// <summary>True for string.</summary>
    public static bool IsString(FSharpType? type) => Name(type) == "System.String";

    /// <summary>True for the built-in number types, without units of measure.</summary>
    public static bool IsNumber(FSharpType? type) => s_numbers.Contains(Name(type)) && !HasMeasure(type);

    /// <summary>True for a number with a unit of measure (<c>float&lt;m&gt;</c>), whose products and quotients have other types.</summary>
    public static bool HasMeasure(FSharpType? type) => type is { HasTypeDefinition: true } && type.GenericArguments.Any(a => a.IsMeasureType || a is { IsGenericParameter: true, GenericParameter.IsMeasure: true });

    /// <summary>True for types whose values have a natural order worth testing: numbers, characters, dates, times and enums.</summary>
    public static bool IsOrdered(FSharpType? type) => IsNumber(type) || s_ordered.Contains(Name(type)) || type is { HasTypeDefinition: true, TypeDefinition.IsEnum: true };

    /// <summary>True for unit.</summary>
    public static bool IsUnit(FSharpType? type) => Name(type) is "Microsoft.FSharp.Core.Unit" or "Microsoft.FSharp.Core.unit";

    private static string WithoutArity(string name)
    {
        int tick = name.IndexOf('`', StringComparison.Ordinal);
        return tick < 0 ? name : name[..tick];
    }
}
