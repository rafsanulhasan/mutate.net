using System.Text.RegularExpressions;

namespace MutateNet.Assembly;

/// <summary>The processor a build is for.</summary>
public enum Processor
{
    /// <summary>x86-64.</summary>
    X64,

    /// <summary>AArch64.</summary>
    Arm64,
}

/// <summary>The kind of object file the assembler writes: it decides section names and symbol prefixes.</summary>
public enum ObjectFormat
{
    /// <summary>Linux and most other systems.</summary>
    Elf,

    /// <summary>macOS.</summary>
    MachO,

    /// <summary>Windows.</summary>
    Coff,
}

/// <summary>What an assembly file is written for.</summary>
/// <param name="Processor">The processor.</param>
/// <param name="Format">The object format.</param>
/// <param name="Nasm">NASM's language rather than the GNU assembler's.</param>
/// <param name="Preprocessed">The C preprocessor reads it first (<c>.S</c>).</param>
internal sealed record AssemblyTarget(Processor Processor, ObjectFormat Format, bool Nasm, bool Preprocessed);

/// <summary>One statement: an instruction, or something else with an empty <see cref="Mnemonic"/>.</summary>
internal sealed record Statement
{
    /// <summary>Where it starts, after its labels.</summary>
    public required int Start { get; init; }

    /// <summary>Where it ends, before a comment.</summary>
    public required int End { get; init; }

    /// <summary>Its text.</summary>
    public required string Text { get; init; }

    /// <summary>The labels in front of it.</summary>
    public IReadOnlyList<string> Labels { get; init; } = [];

    /// <summary>Prefixes such as <c>lock</c>, with the space after them.</summary>
    public string Prefix { get; init; } = "";

    /// <summary>The instruction's name in lower case; empty for a directive or when only labels stand here.</summary>
    public string Mnemonic { get; init; } = "";

    /// <summary>The operands, trimmed.</summary>
    public IReadOnlyList<string> Operands { get; init; } = [];

    /// <summary>Intel operand order without <c>%</c> and <c>$</c>; false for AT&amp;T.</summary>
    public bool Intel { get; init; }

    /// <summary>Whether it can be changed: it is not in a macro or a repeated block, and it is 64-bit code.</summary>
    public bool Open { get; init; }

    /// <summary>The section to go back to after data was written (NASM).</summary>
    public string Section { get; init; } = "";
}

/// <summary>Splits an assembly file into statements.</summary>
internal static partial class AssemblySyntax
{
    /// <summary>The prefixes of x64 instructions.</summary>
    private static readonly HashSet<string> s_prefixes = ["lock", "rep", "repe", "repz", "repne", "repnz", "notrack", "bnd", "data16", "xacquire", "xrelease"];

    /// <summary>NASM's own words that can start a line, besides instructions.</summary>
    private static readonly HashSet<string> s_nasmDirectives =
    [
        "section", "segment", "global", "extern", "static", "common", "required", "default", "bits", "use16", "use32", "use64", "cpu", "org", "absolute", "align", "alignb", "times",
        "db", "dw", "dd", "dq", "dt", "do", "dy", "dz", "resb", "resw", "resd", "resq", "rest", "reso", "resy", "resz", "equ", "incbin", "struc", "endstruc", "istruc", "iend", "at",
    ];

    /// <summary>Whether a file is in NASM's language.</summary>
    public static bool IsNasm(string text) => NasmLine().IsMatch(text) && !GnuLine().IsMatch(text);

    /// <summary>Whether a file is in the language of Microsoft's assembler.</summary>
    public static bool IsMasm(string text) => MasmLine().IsMatch(text) && !GnuLine().IsMatch(text);

    /// <summary>Reads a file.</summary>
    public static IReadOnlyList<Statement> Read(string text, AssemblyTarget target)
    {
        var statements = new List<Statement>();
        bool intel = target.Nasm;
        bool wide = true;
        int closed = 0;
        string section = "";
        foreach ((int from, int to, bool plain) in Split(text, target))
        {
            int start = from;
            var labels = new List<string>();
            while (Label(target).Match(text, start, to - start) is { Success: true } label)
            {
                labels.Add(label.Groups["name"].Value);
                start += label.Length;
            }

            while (start < to && char.IsWhiteSpace(text[start]))
            {
                start++;
            }

            int end = to;
            while (end > start && char.IsWhiteSpace(text[end - 1]))
            {
                end--;
            }

            string code = text[start..end];
            string first = FirstWord().Match(code).Value.ToLowerInvariant();
            bool opens = target.Nasm ? first is "%macro" or "%imacro" or "%rmacro" or "%irmacro" or "%rep" : first is ".macro" or ".rept" or ".irp" or ".irpc" or ".rep";
            bool closes = target.Nasm ? first is "%endmacro" or "%endm" or "%endrep" : first is ".endm" or ".endmacro" or ".endr";
            closed += opens ? 1 : closes && closed > 0 ? -1 : 0;
            if (closed == 0)
            {
                switch (first)
                {
                    case ".intel_syntax":
                        intel = true;
                        break;
                    case ".att_syntax":
                        intel = false;
                        break;
                    case ".code64" or "use64":
                        wide = true;
                        break;
                    case ".code32" or ".code16" or ".code16gcc" or "use32" or "use16":
                        wide = false;
                        break;
                    case "bits" or "[bits" when target.Nasm:
                        wide = code.Contains("64", StringComparison.Ordinal);
                        break;
                    case "section" or "segment" when target.Nasm:
                        section = "";
                        break;
                    case "[section" or "[segment" when target.Nasm:
                        section = code; // the short form does not tell __SECT__
                        break;
                }
            }

            var statement = new Statement { Start = start, End = end, Text = code, Labels = labels, Intel = intel, Section = section };
            bool instruction = plain && code.Length > 0 && char.IsAsciiLetter(code[0]) && !(target.Nasm && s_nasmDirectives.Contains(first)) && !IsAssignment(code);
            statements.Add(instruction ? ReadInstruction(statement with { Open = closed == 0 && wide }) : statement);
        }

        return statements;
    }

    private static bool IsAssignment(string code) => AssignmentPattern().IsMatch(code);

    private static Statement ReadInstruction(Statement statement)
    {
        string code = statement.Text;
        int at = 0;
        while (FirstWord().Match(code[at..]).Value is { Length: > 0 } word && s_prefixes.Contains(word.ToLowerInvariant()) && at + word.Length < code.Length)
        {
            at += word.Length;
            while (at < code.Length && char.IsWhiteSpace(code[at]))
            {
                at++;
            }
        }

        string mnemonic = FirstWord().Match(code[at..]).Value;
        return statement with { Prefix = code[..at], Mnemonic = mnemonic.ToLowerInvariant(), Operands = Operands(code[(at + mnemonic.Length)..]) };
    }

    private static List<string> Operands(string text)
    {
        var operands = new List<string>();
        int depth = 0;
        int start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            switch (text[i])
            {
                case '(' or '[' or '{':
                    depth++;
                    break;
                case ')' or ']' or '}':
                    depth--;
                    break;
                case ',' when depth == 0:
                    operands.Add(text[start..i].Trim());
                    start = i + 1;
                    break;
            }
        }

        string last = text[start..].Trim();
        if (last.Length > 0 || operands.Count > 0)
        {
            operands.Add(last);
        }

        return operands;
    }

    /// <summary>
    /// The statements of a file without their comments. Not plain are preprocessor lines, statements over several lines
    /// and statements with a comment in the middle.
    /// </summary>
    private static IEnumerable<(int Start, int End, bool Plain)> Split(string text, AssemblyTarget target)
    {
        bool arm = target.Processor == Processor.Arm64;
        bool semicolonComments = target.Nasm || arm && target.Format == ObjectFormat.MachO;
        int i = 0;
        bool lineStart = true;
        while (i < text.Length)
        {
            int start = i;
            int end = -1;
            bool plain = true;
            int first = i;
            while (first < text.Length && text[first] is ' ' or '\t')
            {
                first++;
            }

            // '#' at the start of a line: the C preprocessor's, or a comment. NASM's preprocessor lines can go on too.
            if (lineStart && !target.Nasm && first < text.Length && text[first] == '#')
            {
                i = EndOfLine(text, first, target.Preprocessed);
                if (target.Preprocessed)
                {
                    yield return (first, i, false);
                }

                i++;
                continue;
            }

            for (; i < text.Length; i++)
            {
                char c = text[i];
                char next = i + 1 < text.Length ? text[i + 1] : '\0';
                if (c == '\n')
                {
                    break;
                }

                if (c == '\\' && target.Nasm && EndsLine(text, i + 1, out int newline))
                {
                    plain = false;
                    i = newline;
                }
                else if (c == ';' && semicolonComments || c == '#' && !arm && !target.Nasm || c == '/' && next == '/' && !target.Nasm)
                {
                    end = i;
                    i = EndOfLine(text, i, false);
                    break;
                }
                else if (c == ';' && !target.Nasm)
                {
                    break;
                }
                else if (c == '/' && next == '*' && !target.Nasm)
                {
                    int close = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    int after = close < 0 ? text.Length : close + 2;
                    if (string.IsNullOrWhiteSpace(text[start..i]))
                    {
                        start = after;
                    }
                    else if (EndsLine(text, after, out _))
                    {
                        end = i;
                    }
                    else
                    {
                        plain = false;
                    }

                    i = after - 1;
                }
                else if (c == '"' || target.Nasm && c is '\'' or '`')
                {
                    i = EndOfString(text, i, escapes: !target.Nasm || c == '`');
                }
                else if (c == '\'')
                {
                    // The GNU assembler's character: 'a, '\n, and often a quote after it.
                    i += next == '\\' ? 2 : 1;
                    i += i + 1 < text.Length && text[i + 1] == '\'' ? 1 : 0;
                }
            }

            end = end < 0 ? Math.Min(i, text.Length) : end;
            lineStart = i >= text.Length || text[i] == '\n';
            i++;
            if (!string.IsNullOrWhiteSpace(text[Math.Min(start, end)..end]))
            {
                yield return (start, end, plain);
            }
        }
    }

    private static bool EndsLine(string text, int from, out int newline)
    {
        newline = from;
        while (newline < text.Length && text[newline] is ' ' or '\t' or '\r')
        {
            newline++;
        }

        return newline >= text.Length || text[newline] == '\n';
    }

    private static int EndOfLine(string text, int from, bool continues)
    {
        int end = from;
        while (true)
        {
            end = text.IndexOf('\n', end);
            if (end < 0)
            {
                return text.Length;
            }

            if (!continues || !text.AsSpan(from, end - from).TrimEnd('\r').EndsWith("\\"))
            {
                return end;
            }

            end++;
        }
    }

    private static int EndOfString(string text, int open, bool escapes)
    {
        for (int i = open + 1; i < text.Length; i++)
        {
            if (text[i] == '\\' && escapes)
            {
                i++;
            }
            else if (text[i] == text[open])
            {
                return i;
            }
            else if (text[i] == '\n')
            {
                return i - 1; // not closed: the line ends it
            }
        }

        return text.Length - 1;
    }

    private static Regex Label(AssemblyTarget target) => target.Nasm ? NasmLabel() : GnuLabel();

    // A match at the start of the given part of the text only (\G).
    [GeneratedRegex("""\G\s*(?<name>[\w.$]+|"[^"\n]*")\s*:(?!:)""")]
    private static partial Regex GnuLabel();

    [GeneratedRegex(@"\G\s*(?<name>[\w.$#@~?]+)\s*:(?!:)")]
    private static partial Regex NasmLabel();

    [GeneratedRegex(@"^[^\s,;]+")]
    private static partial Regex FirstWord();

    [GeneratedRegex(@"^[\w.$]+\s*(?:=|(?i:equ)\s)")]
    private static partial Regex AssignmentPattern();

    [GeneratedRegex(@"^\s*(?:\[?(?:section|segment|bits)\s|global\s|extern\s|default\s+rel|%(?:include|define|macro|if))", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex NasmLine();

    [GeneratedRegex(@"^\s*\.(?:globl|global|text|section|type|intel_syntax|p2align|balign)\b", RegexOptions.Multiline)]
    private static partial Regex GnuLine();

    [GeneratedRegex(@"^\s*(?:\.(?:code|model|const)\b|\w+\s+(?:proc|endp|segment)\b|includelib\s)", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex MasmLine();
}
