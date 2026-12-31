using System.Collections.Concurrent;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

namespace MutateNet.Mtp;

/// <summary>
/// Adds guards to the mutated assemblies: every loop counts its passes, and every method that can call itself counts its calls and looks
/// at how much of the stack is left. A mutant is a place in the source that counts on its own; the guards see what holds no mutant, such
/// as <c>for (;;)</c>, or code that <c>--mutate</c> leaves out. They count only while a run is late (<see cref="ControlPage.StartWatching"/>),
/// so in an ordinary run a loop pays for one look at a flag.
/// </summary>
/// <remarks>
/// Works on the built assembly, so C# and F# are the same to it, and a guard cannot fail to compile. One instance serves all test
/// projects of a run, so an assembly that several of them load is rewritten once.
/// </remarks>
/// <param name="mutantCount">The highest mutant id: the guards' counters follow.</param>
public sealed class LoopGuards(int mutantCount)
{
    private const string RuntimeNamespace = "MutateNet.Runtime";
    private const string ControlType = RuntimeNamespace + ".MutantControl";

    private readonly ConcurrentDictionary<(string Mutated, bool Optimize), Lazy<byte[]?>> _assemblies = new();
    private int _slots = mutantCount;

    /// <summary>The highest counter in use: a page needs room for it.</summary>
    internal int Slots => Volatile.Read(ref _slots);

    /// <summary>
    /// Replaces the copy of a mutated assembly at <paramref name="path"/> in a sandbox by one with guards. One that cannot be rewritten
    /// stays as it is: the hit limit and the time limit are still there.
    /// </summary>
    /// <param name="mutated">The mutated assembly that it is a copy of.</param>
    /// <param name="path">The copy.</param>
    /// <param name="optimize">Also lets the just-in-time compiler optimize it (<see cref="SandboxAssembly.Optimize"/>).</param>
    internal void Add(string mutated, string path, bool optimize = false)
    {
        if (_assemblies.GetOrAdd((mutated, optimize), key => new Lazy<byte[]?>(() => SandboxAssembly.TryRead(key.Mutated, module => Rewrite(module) | (key.Optimize && SandboxAssembly.Optimize(module))))).Value is { } bytes)
        {
            File.WriteAllBytes(path, bytes); // a plain copy, never a link
        }
    }

    private bool Rewrite(ModuleDefinition module)
    {
        if (module.GetType(ControlType) is not { } control || (module.Attributes & ModuleAttributes.ILOnly) == 0)
        {
            return false;
        }

        MethodDefinition loop = control.Methods.Single(m => m.Name == "Loop");
        MethodDefinition enter = control.Methods.Single(m => m.Name == "Enter");
        MethodDefinition[] methods = [.. module.GetTypes().Where(t => !IsRuntime(t)).SelectMany(t => t.Methods).Where(m => m.HasBody)];
        HashSet<MethodDefinition> recursive = MethodCycles.Find(methods);
        var places = new List<(MethodDefinition Method, Instruction[] Jumps, bool Enters)>();
        int count = 0;
        foreach (MethodDefinition method in methods)
        {
            Instruction[] jumps = [.. method.Body.Instructions.Where(JumpsBack)];
            bool enters = recursive.Contains(method);
            if (jumps.Length > 0 || enters)
            {
                places.Add((method, jumps, enters));
                count += jumps.Length + (enters ? 1 : 0);
            }
        }

        int id = Interlocked.Add(ref _slots, count) - count;
        foreach ((MethodDefinition method, Instruction[] jumps, bool enters) in places)
        {
            method.Body.SimplifyMacros(); // short jumps may not reach any more
            ILProcessor il = method.Body.GetILProcessor();
            foreach (Instruction jump in jumps)
            {
                // The jump becomes the first instruction of the guard, so that whatever leads to it, jumps too, passes the guard.
                Instruction moved = il.Create(OpCodes.Nop);
                (moved.OpCode, moved.Operand) = (jump.OpCode, jump.Operand);
                (jump.OpCode, jump.Operand) = (OpCodes.Ldc_I4, ++id);
                Instruction call = il.Create(OpCodes.Call, loop);
                il.InsertAfter(jump, call);
                il.InsertAfter(call, moved);
            }

            if (enters)
            {
                Instruction first = method.Body.Instructions[0];
                il.InsertBefore(first, il.Create(OpCodes.Ldc_I4, ++id));
                il.InsertBefore(first, il.Create(OpCodes.Call, enter));
            }

            method.Body.OptimizeMacros();
        }

        return count > 0;
    }

    private static bool IsRuntime(TypeDefinition type)
    {
        while (type.DeclaringType is { } outer)
        {
            type = outer;
        }

        return type.Namespace == RuntimeNamespace;
    }

    /// <summary>Every loop has a jump to code before it.</summary>
    private static bool JumpsBack(Instruction instruction) => instruction.Operand switch
    {
        Instruction target => target.Offset <= instruction.Offset,
        Instruction[] targets => targets.Any(t => t.Offset <= instruction.Offset),
        _ => false,
    };
}

/// <summary>Finds the methods of an assembly that can call themselves, directly or through others.</summary>
internal static class MethodCycles
{
    /// <summary>
    /// The methods on a cycle of calls. A call of a virtual method can lead to every method of that name, a lambda or a state machine is
    /// taken to run where it is made. Calls that come back through another assembly are not seen, so that a comparer that a
    /// sort calls is not on a cycle.
    /// </summary>
    public static HashSet<MethodDefinition> Find(IReadOnlyList<MethodDefinition> methods)
    {
        var index = new Dictionary<MethodDefinition, int>();
        foreach (MethodDefinition method in methods)
        {
            index.Add(method, index.Count);
        }

        ILookup<(string, int), int> virtuals = methods.Where(m => m.IsVirtual).ToLookup(m => (SimpleName(m.Name), m.Parameters.Count), m => index[m]);
        int[][] calls = [.. methods.Select(m => Calls(m, index, virtuals))];
        return [.. OnCycles(calls).Select(i => methods[i])];
    }

    private static int[] Calls(MethodDefinition method, Dictionary<MethodDefinition, int> index, ILookup<(string, int), int> virtuals)
    {
        var called = new HashSet<int>();
        foreach (Instruction instruction in method.Body.Instructions)
        {
            if (instruction.Operand is MethodReference reference)
            {
                TypeDefinition? type = Local(reference.DeclaringType, method.Module);
                AddGenerated(type);
                if (type is null || reference.GetElementMethod().Resolve() is not { } target)
                {
                    continue;
                }

                if (index.TryGetValue(target, out int i))
                {
                    called.Add(i);
                }

                if (target.IsVirtual && instruction.OpCode.Code is Code.Callvirt or Code.Ldvirtftn)
                {
                    called.UnionWith(virtuals[(SimpleName(target.Name), target.Parameters.Count)]);
                }
            }
        }

        foreach (VariableDefinition variable in method.Body.Variables)
        {
            AddGenerated(Local(variable.VariableType, method.Module));
        }

        return [.. called];

        // Lambdas of F#, and the state machines of async methods and iterators, are types that other assemblies call.
        void AddGenerated(TypeDefinition? type)
        {
            if (type is not null && type != method.DeclaringType && (type.Name.Contains('@', StringComparison.Ordinal) || type.Name.StartsWith('<')))
            {
                foreach (MethodDefinition member in type.Methods.Where(m => m.IsVirtual))
                {
                    if (index.TryGetValue(member, out int i))
                    {
                        called.Add(i);
                    }
                }
            }
        }
    }

    /// <summary>The type when it is one of the module, without looking for other assemblies.</summary>
    private static TypeDefinition? Local(TypeReference? type, ModuleDefinition module)
    {
        TypeReference? element = type?.GetElementType();
        return element is TypeDefinition definition ? definition : element is not null and not GenericParameter && element.Scope == module ? element.Resolve() : null;
    }

    /// <summary>An explicit implementation has the interface in its name.</summary>
    private static string SimpleName(string name) => name[(name.LastIndexOf('.') + 1)..];

    /// <summary>Tarjan's strongly connected components, without recursion: the members of those with more than one, or with a call to itself.</summary>
    internal static List<int> OnCycles(int[][] calls)
    {
        var found = new List<int>();
        var order = new int[calls.Length]; // 0: not seen yet
        var low = new int[calls.Length];
        var open = new bool[calls.Length];
        var component = new Stack<int>();
        var path = new Stack<(int Node, int Next)>();
        int seen = 0;
        for (int root = 0; root < calls.Length; root++)
        {
            if (order[root] != 0)
            {
                continue;
            }

            Visit(root);
            while (path.TryPop(out (int Node, int Next) at))
            {
                (int node, int next) = at;
                if (next < calls[node].Length)
                {
                    path.Push((node, next + 1));
                    int target = calls[node][next];
                    if (order[target] == 0)
                    {
                        Visit(target);
                    }
                    else if (open[target])
                    {
                        low[node] = Math.Min(low[node], order[target]);
                    }

                    continue;
                }

                if (path.TryPeek(out (int Node, int Next) caller))
                {
                    low[caller.Node] = Math.Min(low[caller.Node], low[node]);
                }

                if (low[node] == order[node])
                {
                    var members = new List<int>();
                    int member;
                    do
                    {
                        member = component.Pop();
                        open[member] = false;
                        members.Add(member);
                    }
                    while (member != node);

                    if (members.Count > 1 || calls[node].Contains(node))
                    {
                        found.AddRange(members);
                    }
                }
            }
        }

        return found;

        void Visit(int node)
        {
            order[node] = low[node] = ++seen;
            open[node] = true;
            component.Push(node);
            path.Push((node, 0));
        }
    }
}
