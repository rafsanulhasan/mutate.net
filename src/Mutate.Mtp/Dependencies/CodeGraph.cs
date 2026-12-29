using System.Globalization;
using System.Text;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MutateNet.Core;

namespace MutateNet.Mtp.Dependencies;

/// <summary>
/// The types and methods of an application's own assemblies, what each one contains and what each one uses, read from the
/// compiled code. That covers what source files do not show: generated code, inlined constants, compiler switches, and F#.
/// </summary>
/// <remarks>
/// A call through an interface or a base class leads to the implementations in types that are used too. Where code finds
/// other code by reflection, no graph can tell what runs: such a method is marked (<see cref="Reach"/>).
/// </remarks>
internal sealed class CodeGraph
{
    // Attributes that change nothing at run time, or that name generated types.
    private static readonly HashSet<string> s_ignoredAttributes = new(StringComparer.Ordinal)
    {
        "System.Runtime.CompilerServices.CompilerGeneratedAttribute", "System.Runtime.CompilerServices.AsyncStateMachineAttribute",
        "System.Runtime.CompilerServices.IteratorStateMachineAttribute", "System.Runtime.CompilerServices.AsyncIteratorStateMachineAttribute",
        "System.Diagnostics.DebuggerBrowsableAttribute", "System.Diagnostics.DebuggerHiddenAttribute", "System.Diagnostics.DebuggerStepThroughAttribute",
        "System.Diagnostics.DebuggerDisplayAttribute", "System.Diagnostics.DebuggerNonUserCodeAttribute", "System.Diagnostics.DebuggableAttribute",
        // They change with every commit or build.
        "System.Reflection.AssemblyInformationalVersionAttribute", "System.Reflection.AssemblyFileVersionAttribute", "System.Reflection.AssemblyVersionAttribute",
    };

    // Libraries that look at an object only through its properties and the methods it overrides, which count as used anyway.
    private static readonly string[] s_plainGenerics =
    [
        "System.Private.CoreLib", "System.Runtime", "System.Collections", "System.Linq", "System.Threading", "System.Memory", "System.ObjectModel", "System.Reactive", "FSharp.Core", "netstandard", "mscorlib",
        "Shouldly", "FluentAssertions", "AwesomeAssertions", "xunit.assert", "xunit.v3.assert", "nunit.framework", "TUnit.Assertions", "Microsoft.VisualStudio.TestPlatform.TestFramework", "MSTest.TestFramework",
    ];

    private readonly Dictionary<string, Dictionary<string, TypeDefinition>> _types = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<MemberReference, int> _ids = [];
    private readonly List<Node> _nodes = [];
    private readonly CompilerNames _names = new();
    private readonly Dictionary<string, bool[]> _callerInfo = new(StringComparer.Ordinal);
    private readonly Func<string, bool> _searchesForCode;
    private readonly string? _root;

    /// <param name="modules">The application's own assemblies.</param>
    /// <param name="searchesForCode">Whether a library, by its name, looks through the loaded assemblies by itself.</param>
    /// <param name="root">The folder whose path is left out of texts, so that the same code has the same hash in another folder.</param>
    public CodeGraph(IReadOnlyList<ModuleDefinition> modules, Func<string, bool> searchesForCode, string? root)
    {
        _searchesForCode = searchesForCode;
        _root = root?.Replace('\\', '/').TrimEnd('/');
        foreach (ModuleDefinition module in modules)
        {
            _types[module.Assembly.Name.Name] = module.GetTypes().ToDictionary(t => t.FullName, StringComparer.Ordinal);
        }

        foreach (TypeDefinition type in modules.SelectMany(m => m.GetTypes()))
        {
            _names.Learn(type);
            _ids[type] = _nodes.Count;
            _nodes.Add(new Node(type, null));
            foreach (MethodDefinition method in type.Methods)
            {
                _ids[method] = _nodes.Count;
                _nodes.Add(new Node(type, method));
            }
        }

        foreach (Node node in _nodes.Where(n => n.Method is null))
        {
            FindImplementations(node.Type);
        }

        // One after the other: Cecil reads bodies and attributes when they are first asked for.
        foreach (Node node in _nodes)
        {
            var reader = new Reader(this, node);
            node.Hash = node.Method is { } method ? reader.Method(method) : reader.Type(node.Type);
        }
    }

    public IReadOnlyList<Node> Nodes => _nodes;

    /// <summary>A type or a method, with what it contains as a hash and what it uses as indexes of <see cref="Nodes"/>.</summary>
    internal sealed class Node(TypeDefinition type, MethodDefinition? method)
    {
        public TypeDefinition Type { get; } = type;

        public MethodDefinition? Method { get; } = method;

        public string Hash { get; set; } = "";

        /// <summary>Types and methods it uses. A method brings its type with it.</summary>
        public HashSet<int> Uses { get; } = [];

        /// <summary>Types it hands to a library or to reflection, whose every member may then be used.</summary>
        public HashSet<int> HandsOver { get; } = [];

        /// <summary>Types: those of its fields. A library that makes an instance makes these too.</summary>
        public HashSet<int> Holds { get; } = [];

        public Reach Reach { get; set; }

        /// <summary>Types: the methods that stand in for one of a base type or interface once an instance exists.</summary>
        public List<(int Declared, int Implementation)> Implementations { get; } = [];

        /// <summary>Types: methods that a library may call on any instance: they override or implement one of its own.</summary>
        public HashSet<int> CalledByLibraries { get; } = [];

        /// <summary>Methods: the types that stand in for this one.</summary>
        public List<int> ImplementedIn { get; } = [];
    }

    public int IdOf(MemberReference definition) => _ids[definition];

    public TypeDefinition? BaseOf(TypeDefinition type) => type.BaseType is { } parent ? Own(parent) : null;

    /// <summary>The type with a name as test frameworks report it (<c>Shop.Tests.OrderTests+Late</c>), or null.</summary>
    public TypeDefinition? Find(string name)
    {
        string plain = name.Replace('+', '/');
        int generic = plain.IndexOf('<', StringComparison.Ordinal);
        TypeDefinition?[] found = [.. _types.Values.Select(t => t.GetValueOrDefault(plain)).Where(t => t is not null)];
        return generic < 0 && found.Length == 1 ? found[0] : null;
    }

    /// <summary>Every type node that is <paramref name="type"/> or one it inherits from, in the application.</summary>
    private IEnumerable<TypeDefinition> BasesOf(TypeDefinition type)
    {
        for (TypeDefinition? t = type; t is not null; t = BaseOf(t))
        {
            yield return t;
        }
    }

    private HashSet<TypeDefinition> InterfacesOf(TypeDefinition type)
    {
        var found = new HashSet<TypeDefinition>();
        var left = new Stack<TypeDefinition>(BasesOf(type));
        while (left.TryPop(out TypeDefinition? t))
        {
            foreach (InterfaceImplementation implementation in t.Interfaces)
            {
                if (Own(implementation.InterfaceType) is { } own && found.Add(own))
                {
                    left.Push(own);
                }
            }
        }

        return found;
    }

    private void FindImplementations(TypeDefinition type)
    {
        Node node = _nodes[_ids[type]];
        HashSet<TypeDefinition> interfaces = InterfacesOf(type);
        TypeDefinition[] bases = [.. BasesOf(type)];
        foreach (TypeDefinition declaring in interfaces.Concat(bases.Skip(1)))
        {
            foreach (MethodDefinition declared in declaring.Methods.Where(m => m.IsVirtual))
            {
                foreach (MethodDefinition implementation in bases.Concat(interfaces).SelectMany(t => t.Methods).Where(m => m != declared && Implements(m, declared)))
                {
                    node.Implementations.Add((_ids[declared], _ids[implementation]));
                    _nodes[_ids[declared]].ImplementedIn.Add(_ids[type]);
                }
            }
        }

        foreach (MethodDefinition method in bases.SelectMany(t => t.Methods).Where(m => m.IsVirtual && m.HasBody))
        {
            // What it overrides or implements, unless it is all in the application. Without certainty it counts: that only costs time.
            bool own = interfaces.Concat(bases).Any(t => t != method.DeclaringType && t.Methods.Any(d => d.IsVirtual && Implements(method, d)));
            if (!own)
            {
                node.CalledByLibraries.Add(_ids[method]);
            }
        }
    }

    // By name and number of parameters: with generics in between, the types of the parameters would need more care, and one method too many does no harm.
    private static bool Implements(MethodDefinition method, MethodDefinition declared) =>
        method.Parameters.Count == declared.Parameters.Count
        && (method.Name == declared.Name || method.Name.EndsWith("." + declared.Name, StringComparison.Ordinal)
            || method.Overrides.Any(o => o.Name == declared.Name));

    /// <summary>The application's own definition of a type, or null for a library's.</summary>
    private TypeDefinition? Own(TypeReference reference)
    {
        TypeReference element = reference.GetElementType();
        if (element is TypeDefinition definition)
        {
            return _ids.ContainsKey(definition) ? definition : null;
        }

        return element.IsGenericParameter ? null : _types.GetValueOrDefault(AssemblyOf(element))?.GetValueOrDefault(element.FullName);
    }

    private static string AssemblyOf(TypeReference type) => type.GetElementType().Scope switch
    {
        AssemblyNameReference name => name.Name,
        ModuleDefinition module => module.Assembly.Name.Name,
        _ => "",
    };

    /// <summary>The methods a reference can mean, looked for in the type and then in its bases.</summary>
    private MethodDefinition[] Resolve(MethodReference reference, TypeDefinition type)
    {
        MethodReference element = reference.GetElementMethod();
        if (element is MethodDefinition definition)
        {
            return [definition];
        }

        foreach (TypeDefinition t in BasesOf(type))
        {
            MethodDefinition[] same = [.. t.Methods.Where(m => m.Name == element.Name && m.Parameters.Count == element.Parameters.Count && m.GenericParameters.Count == element.GenericParameters.Count)];
            MethodDefinition[] exact = [.. same.Where(m => m.Parameters.Zip(element.Parameters).All(p => p.First.ParameterType.FullName == p.Second.ParameterType.FullName))];
            if (same.Length > 0)
            {
                return exact.Length > 0 ? exact : same;
            }
        }

        return [];
    }

    /// <summary>Which parameters of a constructor the compiler fills with the file, line or member it is used in.</summary>
    private bool[] CallerInfo(MethodReference constructor)
    {
        lock (_callerInfo)
        {
            if (!_callerInfo.TryGetValue(constructor.FullName, out bool[]? filled))
            {
                try
                {
                    filled = [.. constructor.Resolve()?.Parameters.Select(p => p.CustomAttributes.Any(a => a.AttributeType.Name is "CallerFilePathAttribute" or "CallerLineNumberAttribute")) ?? []];
                }
                catch (AssemblyResolutionException)
                {
                    filled = [];
                }

                _callerInfo.Add(constructor.FullName, filled);
            }

            return filled;
        }
    }

    /// <summary>Reads one node: a text of all it contains, which is hashed, and what it uses.</summary>
    private sealed class Reader(CodeGraph graph, Node node)
    {
        private readonly StringBuilder _text = new();

        public string Type(TypeDefinition type)
        {
            Add("type", Name(type), ((int)type.Attributes).ToString(CultureInfo.InvariantCulture), type.PackingSize.ToString(CultureInfo.InvariantCulture), type.ClassSize.ToString(CultureInfo.InvariantCulture));
            Attributes(type);
            Generics(type);
            if (type.BaseType is { } parent)
            {
                Add("base", Name(parent));
                Use(parent);
            }

            foreach (InterfaceImplementation implementation in type.Interfaces)
            {
                Add("interface", Name(implementation.InterfaceType));
                Use(implementation.InterfaceType);
            }

            // <>c holds the lambdas of every method of its type, and <PrivateImplementationDetails> the data of every method:
            // what one method uses of them is part of that method.
            bool shared = type.Name == "<PrivateImplementationDetails>"
                || (type.Name.StartsWith("<>c", StringComparison.Ordinal) && !type.Name.StartsWith("<>c__DisplayClass", StringComparison.Ordinal));
            foreach (FieldDefinition field in shared ? [] : type.Fields.ToArray())
            {
                Add("field", Name(field), Name(field.FieldType), ((int)field.Attributes).ToString(CultureInfo.InvariantCulture), field.HasConstant ? Value(field.Constant) : "");
                Attributes(field);
                // Whatever the field holds was made by code that counts on its own, unless a library makes the instance.
                Hold(field.FieldType);
            }

            foreach (PropertyDefinition property in type.Properties)
            {
                Add("property", property.Name, Name(property.PropertyType));
                Attributes(property);
                // Whoever compares, prints or serializes an instance reads them.
                if (property.GetMethod is { } get)
                {
                    node.Uses.Add(graph._ids[get]);
                }
            }

            foreach (MethodDefinition initializer in type.Methods.Where(m => m is { IsConstructor: true, IsStatic: true }))
            {
                node.Uses.Add(graph._ids[initializer]);
            }

            return Hash();
        }

        public string Method(MethodDefinition method)
        {
            Add("method", Name(method), Name(method.ReturnType), ((int)method.Attributes).ToString(CultureInfo.InvariantCulture), ((int)method.ImplAttributes).ToString(CultureInfo.InvariantCulture));
            node.Uses.Add(graph._ids[method.DeclaringType]);
            Attributes(method);
            Generics(method);
            foreach (ParameterDefinition parameter in method.Parameters)
            {
                Add("parameter", parameter.Name, Name(parameter.ParameterType), ((int)parameter.Attributes).ToString(CultureInfo.InvariantCulture), parameter.HasConstant ? Value(parameter.Constant) : "");
                Attributes(parameter);
            }

            if (method.PInvokeInfo is { } invoke)
            {
                Add("native", invoke.Module.Name, invoke.EntryPoint);
            }

            if (!method.HasBody)
            {
                return Hash();
            }

            Add("locals", method.Body.InitLocals ? "zeroed" : "");
            foreach (VariableDefinition variable in method.Body.Variables)
            {
                Add("local", Name(variable.VariableType));
            }

            // Debug builds are full of them, and they do nothing.
            Instruction[] code = [.. method.Body.Instructions.Where(i => i.OpCode.Code != Code.Nop)];
            var index = new Dictionary<Instruction, int>();
            int next = 0;
            foreach (Instruction instruction in method.Body.Instructions)
            {
                index[instruction] = next;
                next += instruction.OpCode.Code == Code.Nop ? 0 : 1;
            }

            foreach (Instruction instruction in code)
            {
                Add(instruction.OpCode.Name, Operand(instruction, index));
            }

            foreach (ExceptionHandler handler in method.Body.ExceptionHandlers)
            {
                Add("handler", handler.HandlerType.ToString(), At(handler.TryStart), At(handler.TryEnd), At(handler.HandlerStart), At(handler.HandlerEnd), At(handler.FilterStart), handler.CatchType is { } caught ? Name(caught) : "");
            }

            return Hash();

            string At(Instruction? instruction) => instruction is null ? "" : index[instruction].ToString(CultureInfo.InvariantCulture);
        }

        private string Operand(Instruction instruction, Dictionary<Instruction, int> index)
        {
            switch (instruction.Operand)
            {
                case null:
                    return "";
                case string text:
                    return Value(text);
                case Instruction target:
                    return index[target].ToString(CultureInfo.InvariantCulture);
                case Instruction[] targets:
                    return string.Join(',', targets.Select(t => index[t]));
                case VariableDefinition variable:
                    return variable.Index.ToString(CultureInfo.InvariantCulture);
                case ParameterDefinition parameter:
                    return parameter.Index.ToString(CultureInfo.InvariantCulture);
                case MethodReference method:
                    Use(method);
                    return Name(method);
                case FieldReference field:
                    Use(field.DeclaringType);
                    return Name(field);
                case TypeReference type:
                    // typeof can go anywhere from here; a cast or an array cannot.
                    Use(type, handOver: instruction.OpCode.Code == Code.Ldtoken);
                    return Name(type);
                case CallSite site:
                    node.Reach |= Reach.AnyCode;
                    return Name(site.ReturnType);
                default:
                    return Value(instruction.Operand);
            }
        }

        private void Use(MethodReference method)
        {
            TypeReference declaring = method.DeclaringType;
            Use(declaring);
            TypeDefinition? own = graph.Own(declaring);
            if (own is not null)
            {
                foreach (MethodDefinition definition in graph.Resolve(method, own))
                {
                    node.Uses.Add(graph._ids[definition]);
                }
            }
            else if (declaring is not ArrayType)
            {
                string assembly = AssemblyOf(declaring);
                node.Reach |= LibraryReach.Of(assembly, declaring.GetElementType().FullName, method.Name, [.. method.Parameters.Select(p => p.ParameterType.FullName)], !method.HasThis);
                if (graph._searchesForCode(assembly))
                {
                    node.Reach |= Reach.AnyCode;
                }
            }

            if (method is GenericInstanceMethod generic)
            {
                bool handOver = own is null && !IsPlain(declaring);
                foreach (TypeReference argument in generic.GenericArguments)
                {
                    Use(argument, handOver);
                }
            }
        }

        private static bool IsPlain(TypeReference declaring)
        {
            string assembly = AssemblyOf(declaring);
            return declaring.GetElementType().FullName != "System.Activator"
                && s_plainGenerics.Any(p => assembly.Equals(p, StringComparison.OrdinalIgnoreCase)
                    || (p is "System.Collections" or "System.Linq" or "System.Threading" && assembly.StartsWith(p + ".", StringComparison.Ordinal)));
        }

        /// <summary>Uses a type and the types it is made of; with <paramref name="handOver"/>, whoever gets it may use every member.</summary>
        private void Use(TypeReference type, bool handOver = false)
        {
            switch (type)
            {
                case GenericInstanceType generic:
                    bool library = graph.Own(generic) is null && !IsPlain(generic);
                    foreach (TypeReference argument in generic.GenericArguments)
                    {
                        Use(argument, handOver || library);
                    }

                    break;
                case IModifierType modifier:
                    Use(modifier.ElementType, handOver);
                    return;
                case TypeSpecification specification:
                    Use(specification.ElementType, handOver);
                    return;
            }

            if (graph.Own(type) is { } own)
            {
                (handOver ? node.HandsOver : node.Uses).Add(graph._ids[own]);
            }
        }

        private void Hold(TypeReference type)
        {
            if (type is GenericInstanceType generic)
            {
                foreach (TypeReference argument in generic.GenericArguments)
                {
                    Hold(argument);
                }
            }
            else if (type is TypeSpecification specification)
            {
                Hold(specification.ElementType);
            }

            if (graph.Own(type) is { } own)
            {
                node.Holds.Add(graph._ids[own]);
            }
        }

        private void Generics(IGenericParameterProvider provider)
        {
            foreach (GenericParameter parameter in provider.GenericParameters)
            {
                Add("generic", ((int)parameter.Attributes).ToString(CultureInfo.InvariantCulture), string.Join(',', parameter.Constraints.Select(c => Name(c.ConstraintType))));
            }
        }

        public void Attributes(ICustomAttributeProvider provider)
        {
            // In an order of their own: the compiler's says nothing.
            foreach (CustomAttribute attribute in provider.CustomAttributes.OrderBy(a => a.AttributeType.FullName, StringComparer.Ordinal))
            {
                string name = attribute.AttributeType.FullName;
                if (s_ignoredAttributes.Contains(name) || name.StartsWith("System.Runtime.CompilerServices.Nullable", StringComparison.Ordinal))
                {
                    continue;
                }

                Add("attribute", Name(attribute.AttributeType));
                Use(attribute.AttributeType);
                if (graph.Own(attribute.AttributeType) is { } own)
                {
                    node.HandsOver.Add(graph._ids[own]);
                }

                try
                {
                    bool[] filled = attribute.HasConstructorArguments ? graph.CallerInfo(attribute.Constructor) : [];
                    foreach ((int i, CustomAttributeArgument argument) in attribute.ConstructorArguments.Index())
                    {
                        if (i >= filled.Length || !filled[i])
                        {
                            Argument(argument);
                        }
                    }

                    foreach (CustomAttributeNamedArgument named in attribute.Properties.Concat(attribute.Fields).OrderBy(p => p.Name, StringComparer.Ordinal))
                    {
                        Add("named", named.Name);
                        Argument(named.Argument);
                    }
                }
                catch (Exception ex) when (ex is AssemblyResolutionException or NotSupportedException or ArgumentException or InvalidOperationException)
                {
                    // An enum of a library that is not there: the bytes say as much.
                    Add("bytes", Convert.ToHexString(attribute.GetBlob()));
                }
            }
        }

        private void Argument(CustomAttributeArgument argument)
        {
            switch (argument.Value)
            {
                case CustomAttributeArgument boxed:
                    Argument(boxed);
                    break;
                case CustomAttributeArgument[] array:
                    Add("array", array.Length.ToString(CultureInfo.InvariantCulture));
                    foreach (CustomAttributeArgument item in array)
                    {
                        Argument(item);
                    }

                    break;
                case TypeReference type:
                    Add("typeof", Name(type));
                    Use(type, handOver: true);
                    break;
                case string text:
                    Add("text", Value(text));
                    if (graph.Find(text.Split(',')[0]) is { } named)
                    {
                        node.HandsOver.Add(graph._ids[named]);
                    }

                    break;
                default:
                    Add("value", Value(argument.Value));
                    break;
            }
        }

        private string Value(object? value) => value switch
        {
            null => "null",
            string text => Portable(text),
            byte[] bytes => Convert.ToHexString(bytes),
            double number => BitConverter.DoubleToInt64Bits(number).ToString(CultureInfo.InvariantCulture),
            float number => BitConverter.SingleToInt32Bits(number).ToString(CultureInfo.InvariantCulture),
            IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? "",
        };

        /// <summary>A path that the compiler put in ([CallerFilePath]) without the folder that the repository is in.</summary>
        private string Portable(string text) =>
            graph._root is { Length: > 1 } root && text.Length > root.Length && text.Replace('\\', '/').StartsWith(root + "/", StringComparison.OrdinalIgnoreCase)
                ? "~" + text[root.Length..].Replace('\\', '/')
                : text;

        private string Name(TypeReference type)
        {
            if (!CompilerNames.IsGenerated(type.FullName) || type is TypeSpecification or GenericParameter)
            {
                return type switch
                {
                    GenericInstanceType generic => $"{Name(generic.ElementType)}<{string.Join(',', generic.GenericArguments.Select(Name))}>",
                    RequiredModifierType modifier => $"{Name(modifier.ElementType)} modreq({modifier.ModifierType.FullName})",
                    ArrayType or ByReferenceType or PointerType or PinnedType => $"{Name(((TypeSpecification)type).ElementType)}{type.Name[((TypeSpecification)type).ElementType.Name.Length..]}",
                    _ => type.FullName,
                };
            }

            string own = graph._names.Of(type.Name, CompilerNames.Written(type).FullName);
            return type.DeclaringType is { } outer ? $"{Name(outer)}/{own}" : type.Namespace + "." + own;
        }

        private string Name(MethodReference method)
        {
            string arguments = method is GenericInstanceMethod generic ? $"<{string.Join(',', generic.GenericArguments.Select(Name))}>" : "";
            return $"{Name(method.ReturnType)} {Name(method.DeclaringType)}::{Own(method.Name, method.DeclaringType)}{arguments}({string.Join(',', method.Parameters.Select(p => Name(p.ParameterType)))})";
        }

        private string Name(FieldReference field) => $"{Name(field.FieldType)} {Name(field.DeclaringType)}::{Own(field.Name, field.DeclaringType)}";

        private string Own(string name, TypeReference declaring) =>
            CompilerNames.IsGenerated(name) ? graph._names.Of(name, CompilerNames.Written(declaring.GetElementType()).FullName) : name;

        private void Add(params ReadOnlySpan<string> parts)
        {
            foreach (string part in parts)
            {
                _text.Append(part).Append('\0');
            }

            _text.Append('\n');
        }

        public string Finish() => Hash();

        private string Hash() => MutantKeyBuilder.Create().Append(CompilerNames.WithoutChance(_text.ToString())).Build().ToString();
    }

    /// <summary>The hash of an assembly's own attributes, and of the types they hand over.</summary>
    public (string Hash, IReadOnlyCollection<int> Uses) AssemblyAttributes(ModuleDefinition module)
    {
        var node = new Node(module.Types[0], null);
        var reader = new Reader(this, node);
        reader.Attributes(module.Assembly);
        reader.Attributes(module);
        return (reader.Finish(), [.. node.Uses, .. node.HandsOver]);
    }
}
