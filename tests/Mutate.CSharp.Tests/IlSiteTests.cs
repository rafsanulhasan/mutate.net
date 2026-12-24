using Mono.Cecil;
using Mono.Cecil.Cil;
using MutateNet.CSharp.Il;

namespace MutateNet.CSharp.Tests;

/// <summary>The sites the IL mutators find in instructions written by hand: shapes the C# compiler seldom or never writes, but another one can.</summary>
public sealed class IlSiteTests
{
    private static readonly ModuleDefinition s_module = ModuleDefinition.CreateModule("Il", ModuleKind.Dll);

    private static Instruction Op(OpCode code) => Instruction.Create(code);

    private static Instruction Int(int value) => Instruction.Create(OpCodes.Ldc_I4, value);

    private static MethodDefinition Method(params Instruction[] instructions)
    {
        var method = new MethodDefinition("M", MethodAttributes.Static, s_module.TypeSystem.Int32);
        foreach (Instruction instruction in instructions)
        {
            method.Body.Instructions.Add(instruction);
        }

        for (int i = 1; i < instructions.Length; i++)
        {
            instructions[i].Previous = instructions[i - 1];
            instructions[i - 1].Next = instructions[i];
        }

        return method;
    }

    private static string Text(Instruction instruction) => instruction.Operand switch
    {
        null => instruction.OpCode.Name,
        Instruction => instruction.OpCode.Name + " there",
        IFormattable number => $"{instruction.OpCode.Name} {number.ToString(null, System.Globalization.CultureInfo.InvariantCulture)}",
        object other => $"{instruction.OpCode.Name} {other}",
    };

    /// <summary>Each site as "index+length: mutator [new instructions], ...".</summary>
    private static string Sites(MethodDefinition method, Func<Instruction, bool>? mutable = null) =>
        string.Join('\n', IlMutators.FindSites(method, mutable ?? (_ => true), _ => true).Select(s =>
            $"{s.Index}+{s.Instructions.Length}: {string.Join(", ", s.Candidates.Select(c => $"{c.MutatorId["il.".Length..]} [{string.Join("; ", c.Build().Select(Text))}]"))}"));

    private static Instruction Load => Op(OpCodes.Ldarg_0);

    [Fact]
    public void A_mask_of_a_shift_count_is_the_compilers()
    {
        foreach (OpCode shift in (OpCode[])[OpCodes.Shl, OpCodes.Shr, OpCodes.Shr_Un])
        {
            Assert.StartsWith("4+1: bitwise.sh", Sites(Method(Load, Load, Int(31), Op(OpCodes.And), Op(shift))), StringComparison.Ordinal);
            Assert.StartsWith("4+1: bitwise.sh", Sites(Method(Load, Load, Int(63), Op(OpCodes.And), Op(shift))), StringComparison.Ordinal);
        }

        // Another number, another operator before the shift, and a mask with no shift are the code's own.
        Assert.Equal("2+1: number.increment [ldc.i4 16]\n3+1: bitwise.and-to-or [or]\n4+1: bitwise.shl-to-shr [shr]", Sites(Method(Load, Load, Int(15), Op(OpCodes.And), Op(OpCodes.Shl))));
        Assert.Equal("2+1: number.increment [ldc.i4 32]\n3+1: bitwise.or-to-and [and]\n4+1: bitwise.shl-to-shr [shr]", Sites(Method(Load, Load, Int(31), Op(OpCodes.Or), Op(OpCodes.Shl))));
        Assert.Equal("1+1: number.increment [ldc.i4 32]\n2+1: bitwise.and-to-or [or]", Sites(Method(Load, Int(31), Op(OpCodes.And), Op(OpCodes.Ret))));
        Assert.Equal("1+1: number.increment [ldc.i4 32]\n2+1: bitwise.and-to-or [or]", Sites(Method(Load, Int(31), Op(OpCodes.And))));
        Assert.Equal("1+1: number.increment [ldc.i4 32]", Sites(Method(Load, Int(31))));
    }

    [Fact]
    public void A_comparison_and_its_negation_are_one_site_when_nothing_jumps_between_them()
    {
        const string One = "0+3: compare.le-to-lt [clt], compare.le-to-gt [cgt]";
        const string Two = "0+1: compare.gt-to-ge [clt; ldc.i4 0; ceq], compare.gt-to-le [cgt; ldc.i4 0; ceq]\n2+1: compare.eq-to-ne [ceq; ldc.i4 0; ceq]";
        Instruction[] Negated() => [Op(OpCodes.Cgt), Int(0), Op(OpCodes.Ceq), Op(OpCodes.Ret)];
        Instruction[] parts = Negated();

        Assert.Equal(One, Sites(Method(parts)));
        Assert.Equal(One, Sites(Method(parts[..3])));
        Assert.Equal("0+1: compare.gt-to-ge [clt; ldc.i4 0; ceq], compare.gt-to-le [cgt; ldc.i4 0; ceq]", Sites(Method(Op(OpCodes.Cgt))));
        Assert.StartsWith("0+1: compare.gt-to-ge", Sites(Method(Op(OpCodes.Cgt), Int(0))), StringComparison.Ordinal);
        Assert.StartsWith("0+1: compare.gt-to-ge", Sites(Method(Op(OpCodes.Cgt), Int(1), Op(OpCodes.Ceq))), StringComparison.Ordinal);
        Assert.StartsWith("0+1: compare.gt-to-ge", Sites(Method(Op(OpCodes.Cgt), Int(0), Op(OpCodes.Add))), StringComparison.Ordinal);

        // A part under a hidden sequence point is not the comparison's.
        Assert.StartsWith("0+1: compare.gt-to-ge", Sites(Method(parts), i => i != parts[1]), StringComparison.Ordinal);
        Assert.StartsWith("0+1: compare.gt-to-ge", Sites(Method(parts), i => i != parts[2]), StringComparison.Ordinal);

        // A jump into the middle, by a branch, a switch or an exception region.
        for (int target = 0; target <= 3; target++)
        {
            string expected = target is 1 or 2 ? Two : One;
            foreach (Func<Instruction, Instruction> jump in (Func<Instruction, Instruction>[])[t => Instruction.Create(OpCodes.Br, t), t => Instruction.Create(OpCodes.Switch, [t])])
            {
                Instruction[] all = Negated();
                Assert.Equal(expected, Sites(Method([.. all, jump(all[target])])));
            }

            foreach (Action<ExceptionHandler, Instruction> boundary in (Action<ExceptionHandler, Instruction>[])
                [(h, i) => h.TryStart = i, (h, i) => h.TryEnd = i, (h, i) => h.HandlerStart = i, (h, i) => h.HandlerEnd = i, (h, i) => h.FilterStart = i])
            {
                Instruction[] all = Negated();
                MethodDefinition method = Method(all);
                var handler = new ExceptionHandler(ExceptionHandlerType.Catch);
                boundary(handler, all[target]);
                method.Body.ExceptionHandlers.Add(handler);
                Assert.Equal(expected, Sites(method));
            }
        }
    }

    [Fact]
    public void A_comparison_with_null_only_becomes_the_other_one()
    {
        Assert.Equal("1+1: compare.ne-to-eq [ceq]", Sites(Method(Op(OpCodes.Ldnull), Op(OpCodes.Cgt_Un))));
        Assert.Equal("1+3: compare.eq-to-ne [cgt.un]", Sites(Method(Op(OpCodes.Ldnull), Op(OpCodes.Cgt_Un), Int(0), Op(OpCodes.Ceq))));
        Assert.Equal("1+1: compare.eq-to-ne [ceq; ldc.i4 0; ceq]", Sites(Method(Op(OpCodes.Ldnull), Op(OpCodes.Ceq))));
        Assert.Equal("1+3: compare.ne-to-eq [ceq]", Sites(Method(Op(OpCodes.Ldnull), Op(OpCodes.Ceq), Int(0), Op(OpCodes.Ceq))));
        // Not valid on references, so not touched.
        Assert.Equal("", Sites(Method(Op(OpCodes.Ldnull), Op(OpCodes.Clt_Un))));

        IlCandidate negated = Assert.Single(Assert.Single(IlMutators.FindSites(Method(Op(OpCodes.Ldnull), Op(OpCodes.Cgt_Un), Int(0), Op(OpCodes.Ceq)), _ => true, _ => true)).Candidates);
        Assert.Equal(("== null", "!= null", "== null → != null (IL cgt.un; ldc.i4.0; ceq → cgt.un)"), (negated.OriginalText, negated.ReplacementText, negated.Description));
    }

    [Fact]
    public void A_number_is_incremented_when_that_gives_another_one()
    {
        Assert.Equal("0+1: number.increment [ldc.i4 -2147483648]", Sites(Method(Int(int.MaxValue))));
        Assert.Equal("0+1: number.increment [ldc.i8 -9223372036854775808]", Sites(Method(Instruction.Create(OpCodes.Ldc_I8, long.MaxValue))));
        Assert.Equal("0+1: number.increment [ldc.r4 1.5]", Sites(Method(Instruction.Create(OpCodes.Ldc_R4, 0.5f))));
        Assert.Equal("0+1: number.increment [ldc.r8 1.5]", Sites(Method(Instruction.Create(OpCodes.Ldc_R8, 0.5))));
        // From 2^24 (float) and 2^53 (double) on, n + 1 can round to n; n - 1 is still another number there.
        Assert.Equal("0+1: number.increment [ldc.r4 16777216]", Sites(Method(Instruction.Create(OpCodes.Ldc_R4, 16777215f))));
        Assert.Equal("", Sites(Method(Instruction.Create(OpCodes.Ldc_R4, 16777216f))));
        Assert.Equal("0+1: number.increment [ldc.r8 9007199254740992]", Sites(Method(Instruction.Create(OpCodes.Ldc_R8, 9007199254740991.0))));
        Assert.Equal("", Sites(Method(Instruction.Create(OpCodes.Ldc_R8, 9007199254740992.0))));
        Assert.Equal("", Sites(Method(Instruction.Create(OpCodes.Ldc_R8, double.NegativeInfinity))));
        Assert.Equal("", Sites(Method(Load, Op(OpCodes.Nop), Op(OpCodes.Ret))));
    }

    [Fact]
    public void An_instruction_after_a_prefix_belongs_to_it() =>
        Assert.Equal("", Sites(Method(Op(OpCodes.Volatile), Int(5))));
}
