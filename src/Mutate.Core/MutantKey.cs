using System.Buffers.Binary;
using System.IO.Hashing;
using System.Runtime.InteropServices;

namespace MutateNet.Core;

/// <summary>
/// A stable, content-addressed identity for a mutant. It does not change when unrelated code in
/// the same file moves or is reformatted, so cached verdicts survive edits elsewhere.
/// </summary>
public readonly record struct MutantKey(UInt128 Value)
{
    /// <summary>The key as 32 lowercase hex digits.</summary>
    public override string ToString() => Value.ToString("x32", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Parses the form produced by <see cref="ToString"/>.</summary>
    public static MutantKey Parse(string text) =>
        new(UInt128.Parse(text, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture));
}

/// <summary>
/// Builds a <see cref="MutantKey"/> from the parts that define a mutant. Feed it the file, the
/// enclosing member's identity and normalized content, the mutator and the position inside the member.
/// </summary>
public struct MutantKeyBuilder
{
    private XxHash128 _hash;

    /// <summary>Starts a new key.</summary>
    public static MutantKeyBuilder Create() => new() { _hash = new XxHash128() };

    /// <summary>Appends text (length-prefixed, so "ab"+"c" and "a"+"bc" differ).</summary>
    public readonly MutantKeyBuilder Append(ReadOnlySpan<char> text)
    {
        Append(text.Length);
        _hash.Append(MemoryMarshal.AsBytes(text));
        return this;
    }

    /// <summary>Appends a number.</summary>
    public readonly MutantKeyBuilder Append(int value)
    {
        Span<byte> buffer = stackalloc byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(buffer, value);
        _hash.Append(buffer);
        return this;
    }

    /// <summary>Finishes the key.</summary>
    public readonly MutantKey Build() => new(_hash.GetCurrentHashAsUInt128());
}
