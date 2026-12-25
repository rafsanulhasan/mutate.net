using Mono.Cecil;
using Mono.Cecil.Cil;

namespace MutateNet.Mtp;

/// <summary>
/// Tells the conditional jumps that the compiler added on its own (the dispatch of a state machine, <c>Dispose</c> at the end
/// of a <c>using</c>, a lambda that is created once) from those that stand for a choice in the source. Only the latter are branches
/// a test could cover.
/// </summary>
internal sealed class CompilerJumps
{
    private readonly MethodBody _body;
    private readonly IDictionary<Instruction, SequencePoint> _points;
    private readonly bool _stateMachine;
    private readonly int _firstStatement;
    private readonly HashSet<VariableDefinition> _state = [];
    private readonly (int Start, int End)[] _madeFinally;

    public CompilerJumps(MethodDefinition method, IDictionary<Instruction, SequencePoint> points)
    {
        _body = method.Body;
        _points = points;
        _stateMachine = method.Name == "MoveNext" && method.DeclaringType.Fields.Any(f => f.Name == "<>1__state");
        _firstStatement = points.Where(p => !p.Value.IsHidden).Select(p => p.Key.Offset).DefaultIfEmpty().Min();
        if (_stateMachine)
        {
            foreach (Instruction load in _body.Instructions.Where(i => i.Operand is FieldReference { Name: "<>1__state" } && i.Next is not null))
            {
                if (Stored(load.Next) is { } variable)
                {
                    _state.Add(variable);
                }
            }
        }

        // A finally of the source starts with its brace.
        _madeFinally = [.. _body.ExceptionHandlers
            .Where(h => h.HandlerType == ExceptionHandlerType.Finally && (!points.TryGetValue(h.HandlerStart, out SequencePoint? start) || start.IsHidden))
            .Select(h => (h.HandlerStart.Offset, h.HandlerEnd?.Offset ?? int.MaxValue))];
    }

    /// <summary>True when no source code asks for the jump.</summary>
    public bool Contains(Instruction jump)
    {
        // A lambda or method group that is created once: ldsfld cache; dup; brtrue. Without dup when nothing uses it.
        Instruction? kept = jump.Previous is { OpCode.Code: Code.Dup } dup ? dup.Previous : jump.Previous;
        if (kept is { OpCode.Code: Code.Ldsfld, Operand: FieldReference cache }
            && (cache.Name.StartsWith("<>9__", StringComparison.Ordinal) || cache.DeclaringType.Name.StartsWith("<>O", StringComparison.Ordinal)))
        {
            return true;
        }

        if (_madeFinally.Any(f => f.Start <= jump.Offset && jump.Offset < f.End))
        {
            return true;
        }

        // catch (X) when (...): is it an X at all?
        if (jump.Previous is { OpCode.Code: Code.Dup, Previous: { OpCode.Code: Code.Isinst } test }
            && _body.ExceptionHandlers.Any(h => h.FilterStart == test))
        {
            return true;
        }

        // A debug build puts "if (true)" before a switch expression, as a place for a breakpoint.
        if (jump.OpCode.Code is Code.Brtrue or Code.Brtrue_S or Code.Brfalse or Code.Brfalse_S && jump.Previous?.OpCode.Code is Code.Ldc_I4_0 or Code.Ldc_I4_1)
        {
            return true;
        }

        // switch over strings: the hash was equal, so the text is too. The last of several == in a row has the same code; Coverlet leaves both out.
        if (jump is { OpCode.Code: Code.Brtrue or Code.Brtrue_S, Previous.Operand: MethodReference { Name: "op_Equality", DeclaringType.FullName: "System.String" }, Next.OpCode.Code: Code.Br or Code.Br_S })
        {
            return true;
        }

        return _stateMachine && (jump.Offset < _firstStatement || IsAwait(jump) || IsDispatch(jump) || IsRethrow(jump) || IsCaught(jump) || IsDispose(jump));
    }

    // await: did the task end already?
    private static bool IsAwait(Instruction jump) =>
        jump.Previous is { OpCode.FlowControl: FlowControl.Call, Operand: MethodReference { Name: "get_IsCompleted" } };

    // Where was it? The state is compared or switched on at the start of each try block.
    private bool IsDispatch(Instruction jump) =>
        // An async iterator also asks after each yield whether its caller gave up.
        jump.Previous?.Operand is FieldReference { Name: "<>w__disposeMode" }
        || Compared(jump) is { } variable && _state.Contains(variable);

    // An await in one of several catch blocks: a local says which block caught something. It is only ever given constants, or the
    // field that keeps the number. A local of the source could be such a one too, but the statement that compares it does not start
    // with a hidden point. (A debug build does put one before the jump of "if (a && b)", but that is a brfalse.)
    private bool IsCaught(Instruction jump) =>
        jump.OpCode.Code is Code.Beq or Code.Beq_S or Code.Bne_Un or Code.Bne_Un_S or Code.Switch
        && Compared(jump) is { } variable
        && _body.Instructions.Where(i => Stored(i) == variable).All(i => i.Previous?.OpCode.Code is >= Code.Ldc_I4_M1 and <= Code.Ldc_I4 || IsNumberOfWay(i.Previous))
        && IsHidden(jump);

    private bool IsHidden(Instruction instruction)
    {
        for (Instruction? i = instruction; i is not null; i = i.Previous)
        {
            if (_points.TryGetValue(i, out SequencePoint? point))
            {
                return point.IsHidden;
            }
        }

        return false;
    }

    /// <summary>The local that the jump compares with a constant, or switches on.</summary>
    private VariableDefinition? Compared(Instruction jump)
    {
        Instruction? value = jump.Previous;
        for (int i = 0; i < 3 && value is not null; i++, value = value.Previous)
        {
            if (Loaded(value) is { } variable)
            {
                return variable;
            }

            if (value.OpCode.StackBehaviourPop != StackBehaviour.Pop0 && value.OpCode.Code is not (Code.Sub or Code.Add))
            {
                return null;
            }
        }

        return null;
    }

    // An await in a catch or finally block, or an await foreach or using: what was caught is kept in a field, along with a number that
    // says which way the block ended, and is thrown again after it.
    private static bool IsRethrow(Instruction jump)
    {
        Instruction? kept = jump.Previous;
        while (kept is not null && (IsLocal(kept.OpCode.Code) || kept.OpCode.Code == Code.Dup))
        {
            kept = kept.Previous;
        }

        if (IsExceptionTest(kept) || After(jump, 3).Any(IsExceptionTest))
        {
            return true;
        }

        Instruction? number = jump.Previous;
        while (number is not null && (IsLocal(number.OpCode.Code) || number.OpCode.Code == Code.Ldc_I4_1))
        {
            number = number.Previous;
        }

        return IsNumberOfWay(number);
    }

    private static bool IsNumberOfWay(Instruction? instruction) =>
        instruction is { OpCode.Code: Code.Ldfld, Operand: FieldReference { FieldType.MetadataType: MetadataType.Int32 } field }
        && (field.Name.StartsWith("<>7__wrap", StringComparison.Ordinal) || field.Name.StartsWith("<>s__", StringComparison.Ordinal));

    private static bool IsExceptionTest(Instruction? instruction) =>
        instruction is { OpCode.Code: Code.Isinst, Operand: TypeReference { FullName: "System.Exception" } };

    // await using and await foreach: is there anything to dispose of?
    private static bool IsDispose(Instruction jump) =>
        After(jump, 4).Any(i => i.Operand is MethodReference { Name: "DisposeAsync" });

    private static IEnumerable<Instruction> After(Instruction jump, int count)
    {
        Instruction? next = jump.Next;
        for (int i = 0; i < count && next is not null; i++, next = next.Next)
        {
            yield return next;
        }
    }

    private static bool IsLocal(Code code) =>
        code is Code.Stloc or Code.Stloc_S or (>= Code.Stloc_0 and <= Code.Stloc_3) or Code.Ldloc or Code.Ldloc_S or (>= Code.Ldloc_0 and <= Code.Ldloc_3);

    private VariableDefinition? Stored(Instruction instruction) => instruction.OpCode.Code switch
    {
        Code.Stloc_0 => _body.Variables[0],
        Code.Stloc_1 => _body.Variables[1],
        Code.Stloc_2 => _body.Variables[2],
        Code.Stloc_3 => _body.Variables[3],
        Code.Stloc or Code.Stloc_S => (VariableDefinition)instruction.Operand,
        _ => null,
    };

    private VariableDefinition? Loaded(Instruction instruction) => instruction.OpCode.Code switch
    {
        Code.Ldloc_0 => _body.Variables[0],
        Code.Ldloc_1 => _body.Variables[1],
        Code.Ldloc_2 => _body.Variables[2],
        Code.Ldloc_3 => _body.Variables[3],
        Code.Ldloc or Code.Ldloc_S => (VariableDefinition)instruction.Operand,
        _ => null,
    };
}
