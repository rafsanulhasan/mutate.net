using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MutateNet.Core;
using MethodBody = Mono.Cecil.Cil.MethodBody;

namespace MutateNet.CSharp.Architecture;

/// <summary>
/// Makes architecture mutants: one small change each to a type's metadata (its visibility, name, namespace, what it
/// uses) that breaks a design rule and no behaviour. The run-time switch cannot turn such a change on, so each mutant
/// is its own copy of the original assembly (<see cref="IAssemblyVariants"/>).
/// </summary>
/// <remarks>
/// A rule covers a group of types ("handlers are sealed"), so one mutant per type would say the same thing many times.
/// Types with the same namespace and the same name suffix (when several types share it) form a group, and the first
/// type of a group stands for it.
/// </remarks>
internal static partial class ArchitectureEngine
{
    /// <summary>Finds the mutants of the assembly at <paramref name="assemblyPath"/>, the original build of <paramref name="compilation"/>.</summary>
    public static (List<Mutant> Mutants, IAssemblyVariants? Variants) Generate(
        CSharpCompilation compilation,
        string assemblyPath,
        IReadOnlyList<string> testApplications,
        FileFilter files,
        Func<string, bool> enabled,
        int firstMutantId,
        CancellationToken cancellationToken)
    {
        if (!ArchitectureMutators.Descriptors.Any(d => enabled(d.Id)))
        {
            return ([], null);
        }

        var finder = new Finder(compilation, files, enabled, cancellationToken);
        using AssemblyModel model = AssemblyModel.Read(assemblyPath, testApplications);
        finder.Find(model);
        if (finder.Found.Count == 0)
        {
            return ([], null);
        }

        string structure = Structure(model);
        var mutants = new List<Mutant>();
        var edits = new Dictionary<int, Action<ModuleDefinition>>();
        foreach (Found found in finder.Found
            .OrderBy(f => f.Declaration.File, StringComparer.Ordinal)
            .ThenBy(f => f.Declaration.Span.Start)
            .ThenBy(f => f.MutatorId, StringComparer.Ordinal)
            .ThenBy(f => f.Replacement, StringComparer.Ordinal))
        {
            int id = firstMutantId + mutants.Count;
            FileLinePositionSpan lines = found.Declaration.Node.SyntaxTree.GetLineSpan(found.Declaration.Span, cancellationToken);
            mutants.Add(new Mutant
            {
                Id = id,
                Key = MutantKeyBuilder.Create()
                    .Append(found.Declaration.File)
                    .Append(found.MutatorId)
                    .Append(found.TypeName)
                    .Append(found.Replacement)
                    .Append(structure)
                    .Build(),
                MutatorId = found.MutatorId,
                Description = found.Description,
                FilePath = found.Declaration.File,
                Location = new SourceLocation(
                    lines.StartLinePosition.Line + 1,
                    lines.StartLinePosition.Character + 1,
                    lines.EndLinePosition.Line + 1,
                    lines.EndLinePosition.Character + 1,
                    found.Declaration.Span.Start,
                    found.Declaration.Span.Length),
                OriginalText = found.Declaration.Text,
                ReplacementText = found.Replacement,
                Origin = "architecture",
                Status = found.Suppressed ? MutantStatus.Ignored : MutantStatus.Pending,
                StatusReason = found.Suppressed ? "Disabled by a mutate-disable-next-line comment." : null,
            });
            edits[id] = found.Edit;
        }

        string[] references = [.. compilation.References.OfType<PortableExecutableReference>()
            .Select(r => Path.GetDirectoryName(r.FilePath)).OfType<string>().Where(d => d.Length > 0).Distinct(StringComparer.Ordinal)];
        return (mutants, new Variants(Path.GetFileName(assemblyPath), edits, references));
    }

    /// <summary>
    /// The assembly's design as text: every type with its flags, base type, interfaces, attributes and what it uses. Part of
    /// each mutant's key, since a rule reads all of it: a cached verdict is reused while the design is the same.
    /// </summary>
    private static string Structure(AssemblyModel model)
    {
        MutantKeyBuilder builder = MutantKeyBuilder.Create();
        foreach (TypeDefinition type in model.Types.OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            builder.Append(type.FullName);
            builder.Append((int)type.Attributes);
            builder.Append(type.BaseType?.FullName ?? "");
            builder.Append(string.Join(',', type.Interfaces.Select(i => i.InterfaceType.FullName).Order(StringComparer.Ordinal)));
            builder.Append(string.Join(',', type.CustomAttributes.Select(a => a.AttributeType.FullName).Order(StringComparer.Ordinal)));
            builder.Append(string.Join(',', type.Fields.Select(f => $"{f.Name}:{(int)f.Attributes}").Order(StringComparer.Ordinal)));
            builder.Append(string.Join(',', type.Methods.Select(m => $"{m.Name}:{(int)m.Attributes}").Order(StringComparer.Ordinal)));
            builder.Append(string.Join(',', model.UsedBy(type).Select(t => t.FullName).Order(StringComparer.Ordinal)));
        }

        builder.Append(string.Join(',', model.Module.AssemblyReferences.Select(r => r.Name).Order(StringComparer.Ordinal)));
        return builder.Build().ToString();
    }

    /// <summary>Where a type is declared in source.</summary>
    /// <param name="Node">The declaration.</param>
    /// <param name="File">The file, as reports show it.</param>
    /// <param name="Span">The declaration's header: from its first modifier to its name.</param>
    private sealed record Declaration(MemberDeclarationSyntax Node, string File, Microsoft.CodeAnalysis.Text.TextSpan Span)
    {
        public string Text { get; } = Node.SyntaxTree.GetText().ToString(Span);
    }

    private sealed record Found(string MutatorId, string Description, string TypeName, Declaration Declaration, string Replacement, Action<ModuleDefinition> Edit, bool Suppressed);

    private sealed partial class Finder(CSharpCompilation compilation, FileFilter files, Func<string, bool> enabled, CancellationToken cancellationToken)
    {
        private readonly Dictionary<TypeDefinition, Declaration?> _declarations = [];
        private readonly Dictionary<SyntaxTree, Dictionary<int, string[]?>> _suppressions = [];
        private readonly Dictionary<string, int> _suffixes = new(StringComparer.Ordinal);
        private AssemblyModel _model = null!;

        public List<Found> Found { get; } = [];

        // The last word of a PascalCase name of several words: OrderHandler -> Handler.
        [GeneratedRegex("(?<=[a-z0-9])[A-Z][a-z0-9]+$", RegexOptions.CultureInvariant)]
        private static partial Regex LastWord();

        public void Find(AssemblyModel model)
        {
            _model = model;
            foreach (TypeDefinition type in model.Types)
            {
                if (LastWord().Match(BareName(type)) is { Success: true } word)
                {
                    _suffixes[word.Value] = _suffixes.GetValueOrDefault(word.Value) + 1;
                }
            }

            FindShape();
            FindNames();
            FindLayers();
            FindAssemblies(ArchitectureMutators.SiblingDependency, model.Siblings, "another project it has nothing to do with");
            FindAssemblies(ArchitectureMutators.DependentDependency, model.Dependents, "a project that depends on this one");
            FindAssemblies(ArchitectureMutators.PackageDependency, model.Packages, "a package only other projects use");
        }

        private void FindShape()
        {
            Each(ArchitectureMutators.Unseal, t => t.IsClass && t.IsSealed && !t.IsAbstract && !t.IsValueType && !IsDelegate(t), Role, (_, declaration) =>
                (WithoutWord(declaration.Text, "sealed"), "is no longer sealed", t => t.IsSealed = false));

            Each(ArchitectureMutators.MakePublic, t => t.IsNotPublic && t.Name != "Program", Role, (_, declaration) =>
                (declaration.Text.Contains("internal", StringComparison.Ordinal) ? ReplaceWord(declaration.Text, "internal", "public") : "public " + declaration.Text,
                    "is public instead of internal", t => t.IsPublic = true));

            Each(ArchitectureMutators.MakeMutable, IsImmutable, Role, (type, declaration) =>
            {
                string field = type.Fields.First(f => !f.IsStatic).Name;
                string shown = PropertyOf(field);
                return ($"{declaration.Text} /* {shown} is not readonly */", $"has a field that is not readonly ({shown})", t => t.Fields.First(f => f.Name == field).IsInitOnly = false);
            });

            if (enabled(ArchitectureMutators.RemoveAttribute))
            {
                foreach (IGrouping<string, TypeDefinition> carriers in _model.Types
                    .SelectMany(t => t.CustomAttributes.Select(a => (Type: t, Name: a.AttributeType.FullName)).DistinctBy(a => a.Name))
                    .Where(a => !a.Name.StartsWith("System.", StringComparison.Ordinal) && !a.Name.StartsWith("Microsoft.CodeAnalysis.", StringComparison.Ordinal))
                    .GroupBy(a => a.Name, a => a.Type).Where(g => g.Count() > 1))
                {
                    string attribute = carriers.Key;
                    string shown = attribute[(attribute.LastIndexOfAny(['.', '/']) + 1)..];
                    shown = shown.EndsWith("Attribute", StringComparison.Ordinal) ? shown[..^"Attribute".Length] : shown;
                    HashSet<TypeDefinition> set = [.. carriers];
                    Each(ArchitectureMutators.RemoveAttribute, set.Contains, t => t.Namespace, (_, declaration) =>
                        ($"/* without [{shown}] */ {declaration.Text}", $"has lost its [{shown}] attribute", t =>
                        {
                            foreach (CustomAttribute removed in t.CustomAttributes.Where(a => a.AttributeType.FullName == attribute).ToArray())
                            {
                                t.CustomAttributes.Remove(removed);
                            }
                        }));
                }
            }
        }

        private void FindNames()
        {
            // Other assemblies find a type by its name, so only types nobody else refers to can get another one.
            Each(ArchitectureMutators.DropSuffix, t => Suffix(t).Length > 0 && !_model.IsUsedElsewhere(t), Role, (type, declaration) =>
            {
                string bare = BareName(type)[..^Suffix(type).Length];
                string name = FreeName(type.Namespace, bare, type);
                return (ReplaceWord(declaration.Text, BareName(type), name), $"is named {name}, without the suffix {Suffix(type)}", t => t.Name = name + Arity(type));
            });

            Each(ArchitectureMutators.DropInterfacePrefix, t => t.IsInterface && BareName(t) is ['I', >= 'A' and <= 'Z', ..] && !_model.IsUsedElsewhere(t), t => t.Namespace, (type, declaration) =>
            {
                string name = FreeName(type.Namespace, BareName(type)[1..], type);
                return (ReplaceWord(declaration.Text, BareName(type), name), $"is named {name}, without the prefix I", t => t.Name = name + Arity(type));
            });

            Each(ArchitectureMutators.MoveNamespace, t => Suffix(t).Length > 0 && t.Namespace.Contains('.', StringComparison.Ordinal) && !_model.IsUsedElsewhere(t)
                && !Exists(Parent(t.Namespace), t.Name), Role, (type, declaration) =>
            {
                string parent = Parent(type.Namespace);
                return ($"{declaration.Text} /* in namespace {parent} */", $"is in namespace {parent} instead of {type.Namespace}", t => t.Namespace = parent);
            });
        }

        private void FindLayers()
        {
            if (!enabled(ArchitectureMutators.ReverseDependency) && !enabled(ArchitectureMutators.SkipLayer) && !enabled(ArchitectureMutators.PeerDependency))
            {
                return;
            }

            // Which namespace uses which. A namespace and the one it is nested in count as one layer.
            var uses = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
            foreach (TypeDefinition type in _model.Types)
            {
                foreach (TypeDefinition used in _model.UsedBy(type).Where(u => !Nested(type.Namespace, u.Namespace)))
                {
                    SetOf(uses, type.Namespace).Add(used.Namespace);
                }
            }

            foreach ((string user, SortedSet<string> layers) in uses.OrderBy(u => u.Key, StringComparer.Ordinal))
            {
                foreach (string layer in layers)
                {
                    SortedSet<string> below = uses.GetValueOrDefault(layer) ?? [];
                    if (!below.Contains(user))
                    {
                        // A type of the upper layer that uses the lower one: the mutant closes the cycle.
                        AddUse(ArchitectureMutators.ReverseDependency, layer, user, u => _model.UsedBy(u).Any(t => t.Namespace == layer), $"although {user} already uses {layer}");
                    }

                    foreach (string deeper in below.Where(d => d != user && !layers.Contains(d) && !Nested(user, d)))
                    {
                        AddUse(ArchitectureMutators.SkipLayer, user, deeper, u => _model.Types.Any(t => t.Namespace == layer && _model.UsedBy(t).Contains(u)), $"which it used only through {layer}");
                    }
                }

                if (enabled(ArchitectureMutators.PeerDependency))
                {
                    foreach (string peer in uses.Keys.Where(p => p != user && !Nested(user, p) && uses[p].Overlaps(layers)).Order(StringComparer.Ordinal))
                    {
                        if (!Reaches(uses, user, peer) && !Reaches(uses, peer, user))
                        {
                            AddUse(ArchitectureMutators.PeerDependency, user, peer, _ => true, "which had nothing to do with it");
                        }
                    }
                }
            }
        }

        /// <summary>Whether <paramref name="from"/> uses <paramref name="to"/>, directly or through other namespaces.</summary>
        private static bool Reaches(Dictionary<string, SortedSet<string>> uses, string from, string to)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal) { from };
            var queue = new Queue<string>([from]);
            while (queue.TryDequeue(out string? space))
            {
                foreach (string next in uses.GetValueOrDefault(space) ?? [])
                {
                    if (next == to)
                    {
                        return true;
                    }

                    if (seen.Add(next))
                    {
                        queue.Enqueue(next);
                    }
                }
            }

            return false;
        }

        private static SortedSet<string> SetOf(Dictionary<string, SortedSet<string>> map, string key)
        {
            if (!map.TryGetValue(key, out SortedSet<string>? set))
            {
                map[key] = set = new SortedSet<string>(StringComparer.Ordinal);
            }

            return set;
        }

        private void AddUse(string mutatorId, string from, string to, Func<TypeDefinition, bool> linked, string why)
        {
            // Two namespaces can be linked through several layers in between; one mutant says it all.
            TypeDefinition? target = _model.Types.Where(t => t.Namespace == to && !t.HasGenericParameters && linked(t)).MinBy(t => t.FullName, StringComparer.Ordinal);
            if (target is null || Found.Any(f => f.MutatorId == mutatorId && f.TypeName.StartsWith(from + "|" + to + "|", StringComparison.Ordinal)))
            {
                return;
            }

            string name = target.FullName;
            Each(mutatorId, t => t.Namespace == from && HasCode(t), _ => "", (_, declaration) =>
                ($"{declaration.Text} /* uses {name} */", $"uses {name}, {why}", t => Use(t, t.Module.GetType(name))), from + "|" + to + "|");
        }

        private void FindAssemblies(string mutatorId, IReadOnlyList<ModuleDefinition> others, string what)
        {
            foreach (ModuleDefinition other in others)
            {
                string assembly = other.Assembly.Name.Name;
                TypeDefinition? target = other.Types
                    .Where(t => t.IsPublic && !t.HasGenericParameters && t.Namespace.Length > 0)
                    // The types a rule on the assembly's namespace covers come first.
                    .OrderByDescending(t => t.Namespace.StartsWith(assembly, StringComparison.Ordinal))
                    .ThenBy(t => t.FullName, StringComparer.Ordinal)
                    .FirstOrDefault();
                if (target is null)
                {
                    continue;
                }

                string name = target.FullName;
                var reference = new AssemblyNameReference(other.Assembly.Name.Name, other.Assembly.Name.Version) { PublicKeyToken = other.Assembly.Name.PublicKeyToken };
                bool isValueType = target.IsValueType;
                string space = target.Namespace;
                string type = target.Name;
                Each(mutatorId, HasCode, _ => "", (_, declaration) => ($"{declaration.Text} /* uses {name} */", $"uses {name} of {assembly}, {what}", t =>
                {
                    AssemblyNameReference scope = t.Module.AssemblyReferences.FirstOrDefault(r => r.Name == reference.Name) ?? reference;
                    if (scope == reference)
                    {
                        scope = new AssemblyNameReference(reference.Name, reference.Version) { PublicKeyToken = reference.PublicKeyToken };
                        t.Module.AssemblyReferences.Add(scope);
                    }

                    Use(t, new TypeReference(space, type, t.Module, scope, isValueType));
                }), assembly + "|");
            }
        }

        /// <summary>Adds one mutant per group of the types <paramref name="applies"/> accepts, on the group's first type.</summary>
        private void Each(
            string mutatorId,
            Func<TypeDefinition, bool> applies,
            Func<TypeDefinition, string> group,
            Func<TypeDefinition, Declaration, (string Replacement, string Change, Action<TypeDefinition> Edit)> mutate,
            string keyPrefix = "")
        {
            if (!enabled(mutatorId))
            {
                return;
            }

            foreach (IGrouping<string, TypeDefinition> members in _model.Types.Where(applies).Where(t => DeclarationOf(t) is not null).GroupBy(group, StringComparer.Ordinal))
            {
                cancellationToken.ThrowIfCancellationRequested();
                TypeDefinition[] ordered = [.. members.OrderBy(t => t.FullName, StringComparer.Ordinal)];
                TypeDefinition type = ordered.FirstOrDefault(t => !IsSuppressed(t, mutatorId)) ?? ordered[0];
                Declaration declaration = DeclarationOf(type)!;
                (string replacement, string change, Action<TypeDefinition> edit) = mutate(type, declaration);
                string name = type.FullName;
                string others = ordered.Length > 1 && group(type).Length > 0 ? $" (stands for {ordered.Length} similar types)" : "";
                Found.Add(new Found(mutatorId, $"{name} {change}{others}", keyPrefix + name, declaration, replacement, m => edit(m.GetType(name)), IsSuppressed(type, mutatorId)));
            }
        }

        /// <summary>The type's declaration in a file that is mutated; null for a type only generated code or left-out files declare.</summary>
        private Declaration? DeclarationOf(TypeDefinition type)
        {
            if (!_declarations.TryGetValue(type, out Declaration? declaration))
            {
                declaration = compilation.Assembly.GetTypeByMetadataName(type.FullName)?.DeclaringSyntaxReferences
                    .Where(r => files.Includes(r.SyntaxTree, cancellationToken))
                    .Select(r => r.GetSyntax(cancellationToken))
                    .OfType<MemberDeclarationSyntax>()
                    // Of a partial type's declarations, the one with the most modifiers says the most.
                    .OrderByDescending(n => n.Modifiers.Count)
                    .ThenBy(n => n.SyntaxTree.FilePath, StringComparer.Ordinal)
                    .Select(Declare)
                    .FirstOrDefault();
                _declarations[type] = declaration;
            }

            return declaration;
        }

        private Declaration? Declare(MemberDeclarationSyntax node)
        {
            (SyntaxToken keyword, SyntaxToken identifier) = node switch
            {
                TypeDeclarationSyntax type => (type.Keyword, type.Identifier),
                EnumDeclarationSyntax type => (type.EnumKeyword, type.Identifier),
                DelegateDeclarationSyntax type => (type.DelegateKeyword, type.Identifier),
                _ => default,
            };
            if (identifier.IsKind(SyntaxKind.None))
            {
                return null;
            }

            int start = node.Modifiers.Count > 0 ? node.Modifiers[0].SpanStart : keyword.SpanStart;
            return new Declaration(node, files.RelativePath(node.SyntaxTree), Microsoft.CodeAnalysis.Text.TextSpan.FromBounds(start, identifier.Span.End));
        }

        private bool IsSuppressed(TypeDefinition type, string mutatorId)
        {
            Declaration declaration = DeclarationOf(type)!;
            SyntaxTree tree = declaration.Node.SyntaxTree;
            if (!_suppressions.TryGetValue(tree, out Dictionary<int, string[]?>? map))
            {
                _suppressions[tree] = map = MutantGenerator.ReadSuppressions(tree.GetRoot(cancellationToken), tree);
            }

            return MutantGenerator.IsSuppressed(map, tree, declaration.Node, mutatorId);
        }

        private string Role(TypeDefinition type) => $"{type.Namespace}|{Suffix(type)}";

        /// <summary>The type's last word when other types of the assembly end in it too, or "".</summary>
        private string Suffix(TypeDefinition type) =>
            LastWord().Match(BareName(type)) is { Success: true } word && _suffixes.GetValueOrDefault(word.Value) > 1 ? word.Value : "";

        private bool Exists(string space, string name) => _model.Types.Any(t => t.Namespace == space && t.Name == name);

        private string FreeName(string space, string name, TypeDefinition type)
        {
            while (Exists(space, name + Arity(type)))
            {
                name += "Mutant";
            }

            return name;
        }

        private static string BareName(TypeDefinition type) => type.Name.Split('`')[0];

        private static string Arity(TypeDefinition type) => type.Name[BareName(type).Length..];

        private static string Parent(string space) => space[..space.LastIndexOf('.')];

        private static bool Nested(string a, string b) =>
            a == b || a.StartsWith(b + ".", StringComparison.Ordinal) || b.StartsWith(a + ".", StringComparison.Ordinal) || a.Length == 0 || b.Length == 0;

        private static bool IsDelegate(TypeDefinition type) => type.BaseType?.FullName == "System.MulticastDelegate";

        private static bool HasCode(TypeDefinition type) => type.Methods.Any(m => m.HasBody);

        private static bool IsImmutable(TypeDefinition type) =>
            !type.IsEnum && type.Fields.Any(f => !f.IsStatic) && type.Fields.All(f => f.IsStatic || f.IsInitOnly);

        // <Total>k__BackingField -> Total; a captured primary constructor parameter is <total>P.
        private static string PropertyOf(string field) => field.StartsWith('<') && field.IndexOf('>', StringComparison.Ordinal) is int end and > 1 ? field[1..end] : field;

        private static string ReplaceWord(string text, string word, string replacement) =>
            Regex.Replace(text, $@"\b{Regex.Escape(word)}\b", replacement.Replace("$", "$$", StringComparison.Ordinal), RegexOptions.CultureInvariant);

        private static string WithoutWord(string text, string word) => Regex.Replace(text, $@"\b{word}\s+", "", RegexOptions.CultureInvariant);
    }

    /// <summary>
    /// Makes <paramref name="type"/> use <paramref name="target"/> as <c>typeof(T)</c> at the start of a method it already has,
    /// so that no rule on its members sees a new one. It is never run by an architecture test, and harmless if it is.
    /// </summary>
    private static void Use(TypeDefinition type, TypeReference target)
    {
        MethodBody body = (type.Methods.FirstOrDefault(m => m.HasBody && !m.IsConstructor && !m.Name.Contains('<', StringComparison.Ordinal))
            ?? type.Methods.First(m => m.HasBody)).Body;
        ILProcessor il = body.GetILProcessor();
        Instruction first = body.Instructions[0];
        il.InsertBefore(first, il.Create(OpCodes.Ldtoken, target));
        il.InsertBefore(first, il.Create(OpCodes.Pop));
    }

    private sealed class Variants(string assemblyFileName, Dictionary<int, Action<ModuleDefinition>> edits, string[] referenceDirectories) : IAssemblyVariants
    {
        private readonly ConcurrentDictionary<string, (byte[] Assembly, byte[]? Symbols)> _originals = new(StringComparer.Ordinal);

        public string AssemblyFileName => assemblyFileName;

        public IReadOnlyCollection<int> MutantIds => edits.Keys;

        public (byte[] Assembly, byte[]? Symbols) Create(int mutantId, string assemblyPath)
        {
            (byte[] assembly, byte[]? symbols) = _originals.GetOrAdd(assemblyPath, static path =>
            {
                string pdb = Path.ChangeExtension(path, ".pdb");
                byte[]? bytes = File.Exists(pdb) ? File.ReadAllBytes(pdb) : null;
                // Only a portable .pdb ("BSJB") can be written back.
                return (File.ReadAllBytes(path), bytes is [0x42, 0x53, 0x4A, 0x42, ..] ? bytes : null);
            });
            using var resolver = new DefaultAssemblyResolver();
            resolver.AddSearchDirectory(Path.GetDirectoryName(assemblyPath));
            foreach (string directory in referenceDirectories)
            {
                resolver.AddSearchDirectory(directory);
            }

            using var peIn = new MemoryStream(assembly, writable: false);
            using MemoryStream? pdbIn = symbols is null ? null : new MemoryStream(symbols, writable: false);
            using ModuleDefinition module = ModuleDefinition.ReadModule(peIn, new ReaderParameters
            {
                ReadingMode = ReadingMode.Immediate,
                InMemory = true,
                ReadSymbols = pdbIn is not null,
                SymbolReaderProvider = pdbIn is null ? null : new PortablePdbReaderProvider(),
                SymbolStream = pdbIn,
                AssemblyResolver = resolver,
            });
            edits[mutantId](module);
            using var peOut = new MemoryStream();
            using var pdbOut = new MemoryStream();
            module.Write(peOut, new WriterParameters
            {
                WriteSymbols = pdbIn is not null,
                SymbolWriterProvider = pdbIn is null ? null : new PortablePdbWriterProvider(),
                SymbolStream = pdbIn is null ? null : pdbOut,
                DeterministicMvid = true,
            });
            return (peOut.ToArray(), pdbIn is null ? null : pdbOut.ToArray());
        }
    }
}
