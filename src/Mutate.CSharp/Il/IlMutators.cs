using Mono.Cecil;
using Mono.Cecil.Cil;
using MutateNet.Core;

namespace MutateNet.CSharp.Il;

/// <summary>How much of a C# project is mutated in IL rather than in source.</summary>
public enum IlMutationMode
{
    /// <summary>No IL mutation: only source mutants (the default).</summary>
    Off,

    /// <summary>
    /// Source mutation as usual, plus IL mutation of the methods whose code is generated: source-generator output and
    /// other generated files (<c>.g.cs</c>, <c>.designer.cs</c>, files marked <c>&lt;auto-generated&gt;</c>).
    /// </summary>
    Generated,

    /// <summary>No source mutation: every method of the project is mutated in IL.</summary>
    All,
}

/// <summary>One way to change an IL site.</summary>
/// <param name="MutatorId">The <c>il.*</c> mutator id.</param>
/// <param name="Build">Makes the instructions that replace the site (fresh ones on every call).</param>
/// <param name="OriginalText">The site, as shown in reports.</param>
/// <param name="ReplacementText">The replacement, as shown in reports.</param>
/// <param name="Description">A one-line description.</param>
internal sealed record IlCandidate(string MutatorId, Func<Instruction[]> Build, string OriginalText, string ReplacementText, string Description);

/// <summary>
/// A run of instructions that can be replaced: one instruction, or a comparison followed by <c>ldc.i4.0; ceq</c>
/// (its negation, as the compiler writes <c>&lt;=</c>, <c>&gt;=</c> and <c>!=</c>).
/// </summary>
internal sealed record IlSite(Instruction[] Instructions, int Index, IReadOnlyList<IlCandidate> Candidates);

/// <summary>
/// The IL mutators: arithmetic, comparisons and branches, bitwise operators, and boolean, number and string constants.
/// They only propose replacements that keep the evaluation stack's shape and types, so every mutant is valid IL.
/// </summary>
internal static class IlMutators
{
    private enum Relation
    {
        Eq,
        Ne,
        Lt,
        Le,
        Gt,
        Ge,
    }

    private static readonly (Code From, Code To, string Id, string FromText, string ToText)[] s_arithmetic =
    [
        (Code.Add, Code.Sub, "il.arith.add-to-sub", "+", "-"),
        (Code.Add_Ovf, Code.Sub_Ovf, "il.arith.add-to-sub", "+", "-"),
        (Code.Add_Ovf_Un, Code.Sub_Ovf_Un, "il.arith.add-to-sub", "+", "-"),
        (Code.Sub, Code.Add, "il.arith.sub-to-add", "-", "+"),
        (Code.Sub_Ovf, Code.Add_Ovf, "il.arith.sub-to-add", "-", "+"),
        (Code.Sub_Ovf_Un, Code.Add_Ovf_Un, "il.arith.sub-to-add", "-", "+"),
        (Code.Mul, Code.Div, "il.arith.mul-to-div", "*", "/"),
        (Code.Mul_Ovf, Code.Div, "il.arith.mul-to-div", "*", "/"),
        (Code.Mul_Ovf_Un, Code.Div_Un, "il.arith.mul-to-div", "*", "/"),
        (Code.Div, Code.Mul, "il.arith.div-to-mul", "/", "*"),
        (Code.Div_Un, Code.Mul, "il.arith.div-to-mul", "/", "*"),
        (Code.Rem, Code.Mul, "il.arith.rem-to-mul", "%", "*"),
        (Code.Rem_Un, Code.Mul, "il.arith.rem-to-mul", "%", "*"),
        (Code.And, Code.Or, "il.bitwise.and-to-or", "&", "|"),
        (Code.Or, Code.And, "il.bitwise.or-to-and", "|", "&"),
        (Code.Xor, Code.And, "il.bitwise.xor-to-and", "^", "&"),
        (Code.Shl, Code.Shr, "il.bitwise.shl-to-shr", "<<", ">>"),
        (Code.Shr, Code.Shl, "il.bitwise.shr-to-shl", ">>", "<<"),
        (Code.Shr_Un, Code.Shl, "il.bitwise.shr-to-shl", ">>>", "<<"),
    ];

    /// <summary>Every IL mutator id.</summary>
    public static IReadOnlyList<MutatorDescriptor> Descriptors { get; } = BuildDescriptors();

    private static List<MutatorDescriptor> BuildDescriptors()
    {
        var list = new List<MutatorDescriptor>
        {
            new("il.arith.add-to-sub", "il", "IL: add → sub (also the overflow-checked forms)"),
            new("il.arith.sub-to-add", "il", "IL: sub → add"),
            new("il.arith.mul-to-div", "il", "IL: mul → div"),
            new("il.arith.div-to-mul", "il", "IL: div → mul"),
            new("il.arith.rem-to-mul", "il", "IL: rem → mul"),
            new("il.bitwise.and-to-or", "il", "IL: and → or"),
            new("il.bitwise.or-to-and", "il", "IL: or → and"),
            new("il.bitwise.xor-to-and", "il", "IL: xor → and"),
            new("il.bitwise.shl-to-shr", "il", "IL: shl → shr"),
            new("il.bitwise.shr-to-shl", "il", "IL: shr → shl"),
            new("il.branch.true-to-false", "il", "IL: brtrue → brfalse (the branch's condition negated)"),
            new("il.branch.false-to-true", "il", "IL: brfalse → brtrue (the branch's condition negated)"),
            new("il.boolean.true-to-false", "il", "IL: a true constant → false"),
            new("il.boolean.false-to-true", "il", "IL: a false constant → true"),
            new("il.number.increment", "il", "IL: a number constant n → n + 1"),
            new("il.string.to-empty", "il", "IL: a string constant → \"\""),
            new("il.string.empty-to-text", "il", "IL: \"\" → \"mutate.net\""),
        };
        foreach (string kind in (string[])["compare", "branch"])
        {
            string what = kind == "compare" ? "comparison (ceq, cgt, clt and their negations)" : "conditional branch (beq, bne, blt, ble, bgt, bge)";
            foreach (Relation from in Enum.GetValues<Relation>())
            {
                foreach (Relation to in MutationsOf(from))
                {
                    list.Add(new($"il.{kind}.{Name(from)}-to-{Name(to)}", "il", $"IL {what}: {Symbol(from)} → {Symbol(to)}"));
                }
            }
        }

        return [.. list.OrderBy(d => d.Id, StringComparer.Ordinal)];
    }

    /// <summary>Finds the mutable sites of a method body (macros already simplified). Ids are not assigned yet.</summary>
    /// <param name="method">The method; its body must be simplified (no short forms).</param>
    /// <param name="mutable">Whether an instruction may be mutated (not under a hidden sequence point, say).</param>
    /// <param name="enabled">Whether a mutator id is enabled.</param>
    public static List<IlSite> FindSites(MethodDefinition method, Func<Instruction, bool> mutable, Func<string, bool> enabled)
    {
        var sites = new List<IlSite>();
        MethodBody body = method.Body;
        Mono.Collections.Generic.Collection<Instruction> instructions = body.Instructions;
        HashSet<Instruction> targets = BranchTargets(body);
        bool pointers = UsesPointers(body);
        var consumed = new HashSet<Instruction>();

        for (int i = 0; i < instructions.Count; i++)
        {
            Instruction instruction = instructions[i];
            if (consumed.Contains(instruction) || !mutable(instruction) || instruction.Previous?.OpCode.OpCodeType == OpCodeType.Prefix)
            {
                continue;
            }

            var candidates = new List<IlCandidate>();
            Instruction[] site = [instruction];
            Code code = instruction.OpCode.Code;

            // "x << n" is written "x << (n & 31)": the mask is the compiler's, not the code's.
            if (code == Code.Ldc_I4 && instruction.Operand is 31 or 63 && instruction.Next?.OpCode.Code == Code.And
                && instruction.Next.Next?.OpCode.Code is Code.Shl or Code.Shr or Code.Shr_Un)
            {
                consumed.Add(instruction.Next);
                continue;
            }

            if (code is Code.Ceq or Code.Cgt or Code.Cgt_Un or Code.Clt or Code.Clt_Un)
            {
                // A comparison followed by "ldc.i4 0; ceq" is the compiler's negation: one site, so the mutants are
                // the C# operator's (<= → <) instead of three that mean the same.
                bool negated = i + 2 < instructions.Count
                    && IsInt(instructions[i + 1], 0) && instructions[i + 2].OpCode.Code == Code.Ceq
                    && !targets.Contains(instructions[i + 1]) && !targets.Contains(instructions[i + 2])
                    && mutable(instructions[i + 1]) && mutable(instructions[i + 2]);
                if (negated)
                {
                    site = [instruction, instructions[i + 1], instructions[i + 2]];
                }

                // cgt.un after ldnull is "x != null": references only allow ceq and cgt.un.
                bool reference = instruction.Previous?.OpCode.Code == Code.Ldnull;
                AddCompare(candidates, code, negated, reference, enabled);
            }
            else if (BranchRelation(code) is { } branch)
            {
                var target = (Instruction)instruction.Operand;
                foreach (Relation to in MutationsOf(branch.Relation))
                {
                    string id = $"il.branch.{Name(branch.Relation)}-to-{Name(to)}";
                    if (enabled(id))
                    {
                        OpCode replacement = BranchOpCode(to, branch.Unsigned);
                        candidates.Add(new(id, () => [Instruction.Create(replacement, target)], instruction.OpCode.Name, replacement.Name,
                            $"branch if {Symbol(branch.Relation)} → branch if {Symbol(to)} (IL {instruction.OpCode.Name} → {replacement.Name})"));
                    }
                }
            }
            else if (code is Code.Brtrue or Code.Brfalse)
            {
                var target = (Instruction)instruction.Operand;
                bool isTrue = code == Code.Brtrue;
                string id = isTrue ? "il.branch.true-to-false" : "il.branch.false-to-true";
                OpCode replacement = isTrue ? OpCodes.Brfalse : OpCodes.Brtrue;
                if (enabled(id))
                {
                    candidates.Add(new(id, () => [Instruction.Create(replacement, target)], instruction.OpCode.Name, replacement.Name,
                        $"the branch's condition negated (IL {instruction.OpCode.Name} → {replacement.Name})"));
                }
            }
            else if (s_arithmetic.FirstOrDefault(a => a.From == code) is { Id: not null } arithmetic)
            {
                // Arithmetic on pointers could read or write memory it must not: left alone in methods that use them.
                if (!pointers && enabled(arithmetic.Id))
                {
                    OpCode replacement = OpCodeOf(arithmetic.To);
                    candidates.Add(new(arithmetic.Id, () => [Instruction.Create(replacement)], arithmetic.FromText, arithmetic.ToText,
                        $"{arithmetic.FromText} → {arithmetic.ToText} (IL {instruction.OpCode.Name} → {replacement.Name})"));
                }
            }
            else if (code == Code.Ldstr)
            {
                string value = (string)instruction.Operand;
                string id = value.Length == 0 ? "il.string.empty-to-text" : "il.string.to-empty";
                string replacement = value.Length == 0 ? "mutate.net" : "";
                if (enabled(id))
                {
                    candidates.Add(new(id, () => [Instruction.Create(OpCodes.Ldstr, replacement)], Quote(value), Quote(replacement),
                        $"{Quote(value)} → {Quote(replacement)}"));
                }
            }
            else if (code is Code.Ldc_I4 or Code.Ldc_I8 or Code.Ldc_R4 or Code.Ldc_R8)
            {
                AddConstant(candidates, method, instruction, pointers, enabled);
            }

            if (candidates.Count > 0)
            {
                foreach (Instruction part in site)
                {
                    consumed.Add(part);
                }

                sites.Add(new IlSite(site, i, candidates));
            }
        }

        return sites;
    }

    private static void AddCompare(List<IlCandidate> candidates, Code code, bool negated, bool reference, Func<string, bool> enabled)
    {
        bool unsigned = code is Code.Cgt_Un or Code.Clt_Un;
        string original = negated ? $"{OpCodeOf(code).Name}; ldc.i4.0; ceq" : OpCodeOf(code).Name;
        if (reference)
        {
            // ldnull; cgt.un is "!= null", ldnull; cgt.un; ldc.i4.0; ceq is "== null". ldnull; ceq is handled below.
            if (code == Code.Cgt_Un)
            {
                Relation from = negated ? Relation.Eq : Relation.Ne;
                Relation to = negated ? Relation.Ne : Relation.Eq;
                string id = $"il.compare.{Name(from)}-to-{Name(to)}";
                if (enabled(id))
                {
                    Func<Instruction[]> build = to == Relation.Eq ? () => [Instruction.Create(OpCodes.Ceq)] : () => [Instruction.Create(OpCodes.Cgt_Un)];
                    candidates.Add(new(id, build, $"{Symbol(from)} null", $"{Symbol(to)} null", $"{Symbol(from)} null → {Symbol(to)} null (IL {original} → {(to == Relation.Eq ? "ceq" : "cgt.un")})"));
                }

                return;
            }

            if (code != Code.Ceq)
            {
                return;
            }
        }

        Relation relation = (code, negated) switch
        {
            (Code.Ceq, false) => Relation.Eq,
            (Code.Ceq, true) => Relation.Ne,
            (Code.Cgt or Code.Cgt_Un, false) => Relation.Gt,
            (Code.Cgt or Code.Cgt_Un, true) => Relation.Le,
            (_, false) => Relation.Lt,
            _ => Relation.Ge,
        };
        foreach (Relation to in MutationsOf(relation))
        {
            string id = $"il.compare.{Name(relation)}-to-{Name(to)}";
            if (enabled(id))
            {
                Func<Instruction[]> build = () => CompareInstructions(to, unsigned);
                string replacement = string.Join("; ", CompareInstructions(to, unsigned).Select(i => i.OpCode.Code == Code.Ldc_I4 ? "ldc.i4.0" : i.OpCode.Name));
                candidates.Add(new(id, build, Symbol(relation), Symbol(to), $"{Symbol(relation)} → {Symbol(to)} (IL {original} → {replacement})"));
            }
        }
    }

    private static void AddConstant(List<IlCandidate> candidates, MethodDefinition method, Instruction instruction, bool pointers, Func<string, bool> enabled)
    {
        Instruction? next = instruction.Next;
        if (instruction.Operand is int value && value is 0 or 1 && IsBoolean(method, next))
        {
            string id = value == 1 ? "il.boolean.true-to-false" : "il.boolean.false-to-true";
            if (enabled(id))
            {
                int flipped = 1 - value;
                candidates.Add(new(id, () => [Instruction.Create(OpCodes.Ldc_I4, flipped)], value == 1 ? "true" : "false", flipped == 1 ? "true" : "false",
                    $"{(value == 1 ? "true" : "false")} → {(flipped == 1 ? "true" : "false")}"));
            }

            return;
        }

        // "ldc.i4 0; ceq" is a negation or a test for zero: the ceq's own mutant covers it. A constant stored in a
        // compiler-generated field (a state machine's state) is plumbing.
        if (pointers || (instruction.Operand is 0 && next?.OpCode.Code == Code.Ceq) || !enabled("il.number.increment")
            || (next?.OpCode.Code == Code.Stfld && ((FieldReference)next.Operand).Name.StartsWith('<')))
        {
            return;
        }

        (Func<Instruction[]> build, string from, string to)? increment = instruction.Operand switch
        {
            int i => (() => [Instruction.Create(OpCodes.Ldc_I4, unchecked(i + 1))], Text(i), Text(unchecked(i + 1))),
            long l => (() => [Instruction.Create(OpCodes.Ldc_I8, unchecked(l + 1))], Text(l), Text(unchecked(l + 1))),
            float f when float.IsFinite(f) && f + 1 != f => (() => [Instruction.Create(OpCodes.Ldc_R4, f + 1)], Text(f), Text(f + 1)),
            double d when double.IsFinite(d) && d + 1 != d => (() => [Instruction.Create(OpCodes.Ldc_R8, d + 1)], Text(d), Text(d + 1)),
            _ => null,
        };
        if (increment is { } change)
        {
            candidates.Add(new("il.number.increment", change.build, change.from, change.to, $"{change.from} → {change.to}"));
        }

        static string Text(IFormattable value) => value.ToString(null, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>True when the constant before <paramref name="next"/> is stored, passed or returned as a bool.</summary>
    private static bool IsBoolean(MethodDefinition method, Instruction? next)
    {
        if (next is null)
        {
            return false;
        }

        TypeReference? type = next.OpCode.Code switch
        {
            Code.Ret => method.ReturnType,
            Code.Stloc => ((VariableDefinition)next.Operand).VariableType,
            Code.Starg => ((ParameterDefinition)next.Operand).ParameterType,
            Code.Stfld or Code.Stsfld => ((FieldReference)next.Operand).FieldType,
            Code.Call or Code.Callvirt or Code.Newobj when ((MethodReference)next.Operand).Parameters is { Count: > 0 } parameters => parameters[^1].ParameterType,
            _ => null,
        };
        return type?.MetadataType == MetadataType.Boolean;
    }

    private static bool IsInt(Instruction instruction, int value) =>
        instruction.OpCode.Code == Code.Ldc_I4 && instruction.Operand is int operand && operand == value;

    /// <summary>Instructions that something jumps to, or that start or end an exception region.</summary>
    private static HashSet<Instruction> BranchTargets(MethodBody body)
    {
        var targets = new HashSet<Instruction>();
        foreach (Instruction instruction in body.Instructions)
        {
            switch (instruction.Operand)
            {
                case Instruction target:
                    targets.Add(target);
                    break;
                case Instruction[] many:
                    targets.UnionWith(many);
                    break;
            }
        }

        foreach (ExceptionHandler handler in body.ExceptionHandlers)
        {
            foreach (Instruction? boundary in (Instruction?[])[handler.TryStart, handler.TryEnd, handler.HandlerStart, handler.HandlerEnd, handler.FilterStart])
            {
                if (boundary is not null)
                {
                    targets.Add(boundary);
                }
            }
        }

        return targets;
    }

    /// <summary>True when the method works with raw pointers or raw memory, where changed arithmetic could corrupt memory.</summary>
    private static bool UsesPointers(MethodBody body)
    {
        if (body.Method.Parameters.Any(p => IsPointer(p.ParameterType)) || body.Variables.Any(v => IsPointer(v.VariableType)))
        {
            return true;
        }

        foreach (Instruction instruction in body.Instructions)
        {
            switch (instruction.OpCode.Code)
            {
                case Code.Localloc or Code.Cpblk or Code.Initblk:
                    return true;
                case Code.Call or Code.Callvirt when instruction.Operand is MethodReference called
                    && called.DeclaringType.FullName is "System.Runtime.CompilerServices.Unsafe" or "System.Runtime.InteropServices.MemoryMarshal" or "System.Runtime.InteropServices.Marshal":
                    return true;
            }
        }

        return false;

        static bool IsPointer(TypeReference type) => type.IsPointer || type.IsFunctionPointer || (type.IsPinned) || (type is TypeSpecification spec && IsPointer(spec.ElementType));
    }

    private static IEnumerable<Relation> MutationsOf(Relation relation) => relation switch
    {
        Relation.Eq => [Relation.Ne],
        Relation.Ne => [Relation.Eq],
        Relation.Lt => [Relation.Le, Relation.Ge],
        Relation.Le => [Relation.Lt, Relation.Gt],
        Relation.Gt => [Relation.Ge, Relation.Le],
        _ => [Relation.Gt, Relation.Lt],
    };

    private static Instruction[] CompareInstructions(Relation relation, bool unsigned) => relation switch
    {
        Relation.Eq => [Instruction.Create(OpCodes.Ceq)],
        Relation.Ne => [Instruction.Create(OpCodes.Ceq), Instruction.Create(OpCodes.Ldc_I4, 0), Instruction.Create(OpCodes.Ceq)],
        Relation.Gt => [Instruction.Create(unsigned ? OpCodes.Cgt_Un : OpCodes.Cgt)],
        Relation.Le => [Instruction.Create(unsigned ? OpCodes.Cgt_Un : OpCodes.Cgt), Instruction.Create(OpCodes.Ldc_I4, 0), Instruction.Create(OpCodes.Ceq)],
        Relation.Lt => [Instruction.Create(unsigned ? OpCodes.Clt_Un : OpCodes.Clt)],
        _ => [Instruction.Create(unsigned ? OpCodes.Clt_Un : OpCodes.Clt), Instruction.Create(OpCodes.Ldc_I4, 0), Instruction.Create(OpCodes.Ceq)],
    };

    private static (Relation Relation, bool Unsigned)? BranchRelation(Code code) => code switch
    {
        Code.Beq => (Relation.Eq, false),
        Code.Bne_Un => (Relation.Ne, true),
        Code.Blt => (Relation.Lt, false),
        Code.Blt_Un => (Relation.Lt, true),
        Code.Ble => (Relation.Le, false),
        Code.Ble_Un => (Relation.Le, true),
        Code.Bgt => (Relation.Gt, false),
        Code.Bgt_Un => (Relation.Gt, true),
        Code.Bge => (Relation.Ge, false),
        Code.Bge_Un => (Relation.Ge, true),
        _ => null,
    };

    private static OpCode BranchOpCode(Relation relation, bool unsigned) => relation switch
    {
        Relation.Eq => OpCodes.Beq,
        Relation.Ne => OpCodes.Bne_Un,
        Relation.Lt => unsigned ? OpCodes.Blt_Un : OpCodes.Blt,
        Relation.Le => unsigned ? OpCodes.Ble_Un : OpCodes.Ble,
        Relation.Gt => unsigned ? OpCodes.Bgt_Un : OpCodes.Bgt,
        _ => unsigned ? OpCodes.Bge_Un : OpCodes.Bge,
    };

    private static OpCode OpCodeOf(Code code) => code switch
    {
        Code.Add => OpCodes.Add,
        Code.Add_Ovf => OpCodes.Add_Ovf,
        Code.Add_Ovf_Un => OpCodes.Add_Ovf_Un,
        Code.Sub => OpCodes.Sub,
        Code.Sub_Ovf => OpCodes.Sub_Ovf,
        Code.Sub_Ovf_Un => OpCodes.Sub_Ovf_Un,
        Code.Mul => OpCodes.Mul,
        Code.Mul_Ovf => OpCodes.Mul_Ovf,
        Code.Mul_Ovf_Un => OpCodes.Mul_Ovf_Un,
        Code.Div => OpCodes.Div,
        Code.Div_Un => OpCodes.Div_Un,
        Code.Rem => OpCodes.Rem,
        Code.Rem_Un => OpCodes.Rem_Un,
        Code.And => OpCodes.And,
        Code.Or => OpCodes.Or,
        Code.Xor => OpCodes.Xor,
        Code.Shl => OpCodes.Shl,
        Code.Shr => OpCodes.Shr,
        Code.Shr_Un => OpCodes.Shr_Un,
        Code.Ceq => OpCodes.Ceq,
        Code.Cgt => OpCodes.Cgt,
        Code.Cgt_Un => OpCodes.Cgt_Un,
        Code.Clt => OpCodes.Clt,
        Code.Clt_Un => OpCodes.Clt_Un,
        _ => throw new ArgumentOutOfRangeException(nameof(code), code, null),
    };

    private static string Name(Relation relation) => relation.ToString().ToLowerInvariant();

    private static string Symbol(Relation relation) => relation switch
    {
        Relation.Eq => "==",
        Relation.Ne => "!=",
        Relation.Lt => "<",
        Relation.Le => "<=",
        Relation.Gt => ">",
        _ => ">=",
    };

    private static string Quote(string value) =>
        "\"" + (value.Length > 40 ? value[..40] + "…" : value).Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal).Replace("\r", "\\r", StringComparison.Ordinal) + "\"";
}
