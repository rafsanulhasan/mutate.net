using Mono.Cecil;
using Mono.Cecil.Cil;

namespace MutateNet.Mtp.Tests;

/// <summary>Which jumps are the compiler's own, one pattern at a time, in methods written here instruction by instruction.</summary>
public sealed class CompilerJumpsTests
{
    /// <summary>A method in the making. Instructions are ten bytes apart, and jumps lead to the first one.</summary>
    private sealed class Sketch
    {
        private readonly ModuleDefinition _module = ModuleDefinition.CreateModule("Sketch", ModuleKind.Dll);
        private readonly Dictionary<Instruction, SequencePoint> _points = [];

        public Sketch(string method = "MoveNext", string field = "<>1__state")
        {
            Type = new TypeDefinition("", "Shop", TypeAttributes.Class, _module.TypeSystem.Object);
            _module.Types.Add(Type);
            Type.Fields.Add(new FieldDefinition(field, FieldAttributes.Private, _module.TypeSystem.Int32));
            Method = new MethodDefinition(method, MethodAttributes.Private, _module.TypeSystem.Void);
            Type.Methods.Add(Method);
            for (int i = 0; i < 6; i++)
            {
                Method.Body.Variables.Add(new VariableDefinition(_module.TypeSystem.Int32));
            }
        }

        public TypeDefinition Type { get; }

        public MethodDefinition Method { get; }

        public VariableDefinition Local(int index) => Method.Body.Variables[index];

        public FieldReference Field(string name, string type = "Shop") => new(name, _module.TypeSystem.Int32, new TypeReference("", type, _module, _module));

        public MethodReference Call(string name) => new(name, _module.TypeSystem.Void, Type);

        public TypeReference TypeOf(string space, string name) => new(space, name, _module, _module);

        public Instruction Add(OpCode code, object? operand = null)
        {
            Instruction instruction = Instruction.Create(OpCodes.Nop);
            (instruction.OpCode, instruction.Operand, instruction.Offset) = (code, operand, 10 * Method.Body.Instructions.Count);
            Method.Body.Instructions.Add(instruction);
            return instruction;
        }

        public Instruction Jump(OpCode code) => Add(code, Method.Body.Instructions.FirstOrDefault());

        /// <summary>A sequence point: a statement starts here, or, hidden, code that no statement asks for.</summary>
        public Instruction Point(Instruction at, bool hidden = false)
        {
            int line = hidden ? 0xfeefee : 1;
            _points[at] = new SequencePoint(at, new Document("Shop.cs")) { StartLine = line, EndLine = line };
            return at;
        }

        public bool IsMade(Instruction jump) => new CompilerJumps(Method, _points).Contains(jump);
    }

    /// <summary>A method that starts with a statement, so that no jump is before the first one.</summary>
    private static Sketch Started(string method = "MoveNext")
    {
        var sketch = new Sketch(method);
        sketch.Point(sketch.Add(OpCodes.Nop));
        return sketch;
    }

    [Theory]
    [InlineData("<>9__0_1", "Shop", true)]
    [InlineData("0", "<>O__2", true)]
    [InlineData("open", "Shop", false)]
    [InlineData("x<>9__", "x<>O", false)]
    public void A_function_that_is_created_once(string field, string type, bool made)
    {
        Sketch sketch = Started("Run");
        sketch.Add(OpCodes.Ldsfld, sketch.Field(field, type));

        sketch.IsMade(sketch.Jump(OpCodes.Brtrue)).ShouldBe(made);
    }

    [Theory]
    [InlineData("MoveNext", "<>1__state", true)]
    [InlineData("MoveNext", "position", false)]
    [InlineData("Run", "<>1__state", false)]
    public void What_a_state_machine_does_before_its_first_statement(string method, string field, bool made)
    {
        var sketch = new Sketch(method, field);
        sketch.Point(sketch.Add(OpCodes.Ldarg_0), hidden: true);
        Instruction before = sketch.Jump(OpCodes.Brtrue);
        sketch.Add(OpCodes.Ldarg_0);
        Instruction first = sketch.Point(sketch.Jump(OpCodes.Brtrue));

        Assert.Multiple(
            () => sketch.IsMade(before).ShouldBe(made),
            () => sketch.IsMade(first).ShouldBeFalse());
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void A_finally_that_no_statement_starts(bool? hidden, bool made)
    {
        Sketch sketch = Started("Run");
        Instruction start = sketch.Jump(OpCodes.Brtrue);
        sketch.Add(OpCodes.Ldarg_0);
        Instruction within = sketch.Jump(OpCodes.Brtrue);
        Instruction after = sketch.Jump(OpCodes.Brtrue);
        if (hidden is { } known)
        {
            sketch.Point(start, known);
        }

        sketch.Method.Body.ExceptionHandlers.Add(new ExceptionHandler(ExceptionHandlerType.Finally) { HandlerStart = start, HandlerEnd = after });

        new[] { start, within, after }.Select(sketch.IsMade).ShouldBe([made, made, false]);
    }

    [Fact]
    public void The_type_in_front_of_an_exception_filter()
    {
        Sketch sketch = Started("Run");
        Instruction[] tests = new Instruction[2];
        Instruction[] jumps = new Instruction[2];
        for (int i = 0; i < 2; i++)
        {
            tests[i] = sketch.Add(OpCodes.Isinst, sketch.TypeOf("System", "Exception"));
            sketch.Add(OpCodes.Dup);
            jumps[i] = sketch.Jump(OpCodes.Brtrue);
        }

        sketch.Method.Body.ExceptionHandlers.Add(new ExceptionHandler(ExceptionHandlerType.Filter) { FilterStart = tests[0] });

        jumps.Select(sketch.IsMade).ShouldBe([true, false]);
    }

    /// <summary>What a local got, and whether the statement before the jump is a hidden one.</summary>
    [Theory]
    [InlineData("constants", true, true)]
    [InlineData("a parameter too", true, false)]
    [InlineData("the lowest constant", true, true)]
    [InlineData("the longest constant", true, true)]
    [InlineData("constants", false, false)]
    [InlineData("constants", null, false)]
    public void The_number_of_the_catch_block_that_caught_something(string given, bool? hidden, bool made)
    {
        var sketch = new Sketch();
        Instruction[] constants = given switch
        {
            "the lowest constant" => [Instruction.Create(OpCodes.Ldc_I4_M1)],
            "the longest constant" => [Instruction.Create(OpCodes.Ldc_I4, 300)],
            "a parameter too" => [Instruction.Create(OpCodes.Ldc_I4_2), Instruction.Create(OpCodes.Ldarg_0)],
            _ => [Instruction.Create(OpCodes.Ldc_I4_2), Instruction.Create(OpCodes.Ldc_I4_3)],
        };
        foreach (Instruction constant in constants)
        {
            sketch.Add(constant.OpCode, constant.Operand);
            sketch.Add(OpCodes.Stloc_1);
        }

        Instruction load = sketch.Add(OpCodes.Ldloc_1);
        if (hidden is { } known)
        {
            sketch.Point(load, known);
        }

        sketch.Add(OpCodes.Ldc_I4_2);

        sketch.IsMade(sketch.Jump(OpCodes.Beq)).ShouldBe(made);
    }

    public static TheoryData<string[], bool> Comparisons => new()
    {
        { ["ldloc", "switch"], true },
        { ["ldloc", "ldc", "beq"], true },
        { ["ldloc", "ldc", "sub", "switch"], true },
        { ["ldloc", "ldc", "add", "switch"], true },
        { ["ldloc", "ldc", "ldc", "ldc", "beq"], false },
        { ["ldloc", "neg", "switch"], false },
        { ["ldloc", "ldc", "mul", "switch"], false },
        { ["ldc", "beq"], false },
    };

    [Theory]
    [MemberData(nameof(Comparisons))]
    public void A_comparison_with_the_state(string[] codes, bool made)
    {
        Sketch sketch = Started();
        // The body starts with the jump; where the state is read comes later.
        sketch.Method.Body.Instructions.Clear();
        Instruction jump = null!;
        foreach (string code in codes)
        {
            jump = code switch
            {
                "ldloc" => sketch.Add(OpCodes.Ldloc, sketch.Local(5)),
                "ldc" => sketch.Add(OpCodes.Ldc_I4_5),
                "sub" => sketch.Add(OpCodes.Sub),
                "add" => sketch.Add(OpCodes.Add),
                "mul" => sketch.Add(OpCodes.Mul),
                "neg" => sketch.Add(OpCodes.Neg),
                "beq" => sketch.Jump(OpCodes.Beq),
                _ => sketch.Add(OpCodes.Switch, Array.Empty<Instruction>()),
            };
        }

        sketch.Add(OpCodes.Ldarg_0);
        sketch.Add(OpCodes.Ldfld, sketch.Field("<>1__state"));
        sketch.Add(OpCodes.Stloc, sketch.Local(5));

        sketch.IsMade(jump).ShouldBe(made);
    }

    [Theory]
    [InlineData("stloc.0", true)]
    [InlineData("stloc.1", true)]
    [InlineData("stloc.2", true)]
    [InlineData("stloc.3", true)]
    [InlineData("stloc.s", true)]
    [InlineData("stloc", true)]
    [InlineData("ldloc.0", true)]
    [InlineData("ldloc.1", true)]
    [InlineData("ldloc.2", true)]
    [InlineData("ldloc.3", true)]
    [InlineData("ldloc.s", true)]
    [InlineData("ldloc", true)]
    [InlineData("dup", true)]
    [InlineData("ldarg.0", false)]
    [InlineData("ldarg.3", false)]
    [InlineData("ldarg.s", false)]
    [InlineData("ldnull", false)]
    public void An_exception_that_is_kept_and_thrown_again(string code, bool made)
    {
        OpCode kept = typeof(OpCodes).GetFields().Select(f => (OpCode)f.GetValue(null)!).Single(c => c.Name == code);
        Sketch sketch = Started();
        sketch.Add(OpCodes.Isinst, sketch.TypeOf("System", "Exception"));
        sketch.Add(kept, code is "stloc.s" or "stloc" or "ldloc.s" or "ldloc" ? sketch.Local(4) : null);

        sketch.IsMade(sketch.Jump(OpCodes.Brtrue)).ShouldBe(made);
    }

    [Theory]
    [InlineData("<>7__wrap1", true)]
    [InlineData("<>s__4", true)]
    [InlineData("count", false)]
    public void The_number_of_the_way_a_block_ended(string field, bool made)
    {
        Sketch sketch = Started();
        sketch.Add(OpCodes.Ldfld, sketch.Field(field));
        sketch.Add(OpCodes.Stloc_2);
        sketch.Add(OpCodes.Ldloc_2);
        sketch.Add(OpCodes.Ldc_I4_1);

        sketch.IsMade(sketch.Jump(OpCodes.Bne_Un)).ShouldBe(made);
    }

    [Theory]
    [InlineData("exception", 2, true)]
    [InlineData("exception", 3, false)]
    [InlineData("dispose", 3, true)]
    [InlineData("dispose", 4, false)]
    public void What_follows_a_jump(string what, int between, bool made)
    {
        Sketch sketch = Started();
        sketch.Add(OpCodes.Ldarg_0);
        Instruction jump = sketch.Jump(OpCodes.Brtrue);
        for (int i = 0; i < between; i++)
        {
            sketch.Add(OpCodes.Nop);
        }

        if (what == "exception")
        {
            sketch.Add(OpCodes.Isinst, sketch.TypeOf("System", "Exception"));
        }
        else
        {
            sketch.Add(OpCodes.Callvirt, sketch.Call("DisposeAsync"));
        }

        sketch.IsMade(jump).ShouldBe(made);
    }
}
