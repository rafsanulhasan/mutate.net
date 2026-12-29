using System.Reflection.Metadata;
using System.Runtime.InteropServices;
using System.Text.Json;
using Mono.Cecil;
using MutateNet.Core;
using ModuleDefinition = Mono.Cecil.ModuleDefinition;
using TypeDefinition = Mono.Cecil.TypeDefinition;
using MethodDefinition = Mono.Cecil.MethodDefinition;

namespace MutateNet.Mtp.Dependencies;

/// <summary>
/// What the verdicts of a .NET test application depend on, as one fingerprint for each test: the code that the test can reach
/// (<see cref="CodeGraph"/>), and what concerns every test, such as packages, the runtime, and the files next to the application.
/// A verdict is reused only while the fingerprints of all tests that cover the mutant stay the same.
/// </summary>
/// <remarks>
/// It looks at the application as the build made it, so a change shows however it got in: a helper of a helper, a shared or generated
/// file, a package, the SDK or a build setting. Comments and line breaks do not show. Where code looks for other code by
/// reflection, all of the application counts; where it reads files, all files of the repository; and a test that depends on
/// something outside, such as a server or an environment variable, has no fingerprint, so its mutants are always tested again.
/// </remarks>
public sealed class TestDependencies : ITestDependencies
{
    // They look through the test assembly, for tests: what they can find there counts for every test anyway.
    private static readonly string[] s_testLibraries =
    [
        "xunit", "nunit", "MSTest", "TUnit", "Microsoft.Testing", "Microsoft.TestPlatform", "Microsoft.VisualStudio.TestPlatform", "Microsoft.VisualStudio.CodeCoverage", "FSharp.Core", "Shouldly", "FluentAssertions",
        "AwesomeAssertions", "NSubstitute", "Castle.Core", "Moq", "FakeItEasy", "CsCheck", "FsCheck", "bunit", "AngleSharp", "Unquote", "Expecto", "Verify",
    ];

    // Set-up for all tests, wherever it stands.
    private static readonly HashSet<string> s_setUp = new(StringComparer.Ordinal)
    {
        "BeforeAttribute", "AfterAttribute", "BeforeEveryAttribute", "AfterEveryAttribute", "AssemblyInitializeAttribute", "AssemblyCleanupAttribute",
        "GlobalTestInitializeAttribute", "GlobalTestCleanupAttribute", "ModuleInitializerAttribute",
    };

    private readonly CodeGraph _graph;
    private readonly string _common;
    private readonly string _application;
    private readonly Func<string?> _files;
    private readonly ModuleDefinition[] _modules;
    private readonly HashSet<int> _forAll;
    private readonly string _directory;
    private readonly Lazy<Dictionary<string, HashSet<TypeDefinition>>> _typesByFile;
    private readonly Lazy<string> _whole;

    private TestDependencies(string directory, CodeGraph graph, ModuleDefinition[] modules, string common, HashSet<int> forAll, Func<string?> files)
    {
        _directory = directory;
        _forAll = forAll;
        _graph = graph;
        _modules = modules;
        _common = common;
        _files = files;
        _application = modules[0].Assembly.Name.Name;
        _typesByFile = new(TypesByFile);
        _whole = new(() => Hash(_graph.Nodes.Select(n => n.Hash)));
    }

    /// <summary>
    /// Reads the test application, or returns null when it cannot tell what belongs to it; its tests then have no fingerprint.
    /// </summary>
    /// <param name="testApplicationPath">The built test application, outside the sandbox.</param>
    /// <param name="root">The folder of the repository, when known.</param>
    /// <param name="files">A hash of every file that a test may read, or null when that cannot be told.</param>
    public static TestDependencies? Load(string testApplicationPath, string? root, Func<string?> files)
    {
        ArgumentNullException.ThrowIfNull(testApplicationPath);
        try
        {
            return LoadCore(Path.GetFullPath(testApplicationPath), root, files);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or BadImageFormatException or JsonException or InvalidOperationException or KeyNotFoundException or NotSupportedException or ArgumentException)
        {
            return null;
        }
    }

    private static TestDependencies? LoadCore(string application, string? root, Func<string?> files)
    {
        string directory = Path.GetDirectoryName(application)!;
        string name = Path.GetFileNameWithoutExtension(application);
        string dependencies = Path.Combine(directory, name + ".deps.json");
        if (!File.Exists(dependencies))
        {
            return null;
        }

        (HashSet<string> own, HashSet<string> packaged) = ApplicationFiles.Libraries(File.ReadAllBytes(dependencies));
        own.Add(name + ".dll");
        var resolver = new DefaultAssemblyResolver();
        foreach (string known in resolver.GetSearchDirectories())
        {
            resolver.RemoveSearchDirectory(known);
        }

        resolver.AddSearchDirectory(directory);
        resolver.AddSearchDirectory(RuntimeEnvironment.GetRuntimeDirectory());
        string[] assemblies = [.. own.Where(f => File.Exists(Path.Combine(directory, f))).Order(StringComparer.Ordinal).OrderBy(f => f != name + ".dll")];
        ModuleDefinition[] modules = [.. assemblies.Select(f => ModuleDefinition.ReadModule(new MemoryStream(File.ReadAllBytes(Path.Combine(directory, f))), new ReaderParameters { AssemblyResolver = resolver }))];
        var searching = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var graph = new CodeGraph(modules, SearchesForCode, root);
        var common = new List<string>
        {
            "mutate.net " + typeof(TestDependencies).Assembly.ManifestModule.ModuleVersionId,
            Environment.OSVersion.Platform.ToString(),
            ApplicationFiles.RuntimeVersions(Path.Combine(directory, name + ".runtimeconfig.json")),
        };
        HashSet<string> ownFiles = [.. own, .. own.Select(f => Path.ChangeExtension(f, ".pdb")), .. own.Select(f => Path.ChangeExtension(f, ".xml"))];
        foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            string relative = Path.GetRelativePath(directory, file).Replace('\\', '/');
            if (!ownFiles.Contains(relative) && !packaged.Contains(Path.GetFileName(relative)) && !ApplicationFiles.IsLeftBehind(relative))
            {
                common.Add(relative + "=" + ApplicationFiles.Hash(file));
            }
        }

        foreach (Resource resource in modules.SelectMany(m => m.Resources).Where(r => !r.Name.StartsWith("FSharp", StringComparison.Ordinal)))
        {
            common.Add(resource.Name + "=" + (resource is EmbeddedResource embedded ? Hash([Convert.ToHexString(embedded.GetResourceData())]) : ""));
        }

        var forAll = new HashSet<int>();
        foreach (ModuleDefinition module in modules)
        {
            (string hash, IReadOnlyCollection<int> uses) = graph.AssemblyAttributes(module);
            common.Add(hash);
            forAll.UnionWith(uses);
        }

        return new TestDependencies(directory, graph, modules, Hash(common), forAll, files);

        bool SearchesForCode(string library)
        {
            if (!searching.TryGetValue(library, out bool searches))
            {
                string path = Path.Combine(directory, library + ".dll");
                searches = !s_testLibraries.Any(t => library.StartsWith(t, StringComparison.OrdinalIgnoreCase)) && File.Exists(path) && ApplicationFiles.LooksThroughAssemblies(path);
                searching.Add(library, searches);
            }

            return searches;
        }
    }

    /// <inheritdoc/>
    public string Whole => Hash([_common, _whole.Value]);

    /// <inheritdoc/>
    public IReadOnlyList<string?> Fingerprints(IReadOnlyList<TestName> tests, IReadOnlyCollection<TestName> application, Func<int, IEnumerable<string>> files, IReadOnlyCollection<string> staticFiles)
    {
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(application);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(staticFiles);
        ILookup<string, string?> methods = application.Where(t => t.Class is not null).Distinct().ToLookup(t => t.Class!, t => t.Method, StringComparer.Ordinal);
        HashSet<string> testClasses = [.. methods.Select(c => c.Key)];
        var closures = new Dictionary<string, Closure>(StringComparer.Ordinal);
        var single = new Dictionary<TestName, Closure>();
        foreach (string name in testClasses)
        {
            if (_graph.Find(name) is { } type)
            {
                var closure = new Closure(_graph);
                closure.HandOver(_graph.IdOf(type));
                closure.Finish();
                closures[name] = closure;
            }
        }

        Closure forAll = ForAll(testClasses, closures, staticFiles, out bool unknown);
        var hashes = new Dictionary<string, string?>(StringComparer.Ordinal);
        var result = new string?[tests.Count];
        for (int i = 0; i < tests.Count; i++)
        {
            if (unknown || tests[i].Class is not { } name || !closures.TryGetValue(name, out Closure? closure))
            {
                // A framework that names no class, or code that no symbols lead to.
                result[i] = Fingerprint(null, forAll);
                continue;
            }

            string own = "";
            if (tests[i].Method is { } method && _graph.Find(name) is { } testClass && TestsAreApart(testClass) && methods[name].OfType<string>().Where(m => m != method).ToHashSet(StringComparer.Ordinal) is { Count: > 0 } others)
            {
                own = method;
                if (!single.TryGetValue(tests[i], out Closure? one))
                {
                    one = new Closure(_graph);
                    one.HandOver(_graph.IdOf(testClass), others);
                    one.Finish();
                    single.Add(tests[i], one);
                }

                closure = one;
            }

            // Mutants reached through a door the graph does not know, such as reflection inside a package.
            string[] unseen = [.. files(i).Distinct(StringComparer.OrdinalIgnoreCase).Where(f => !Sees(f, closure, forAll)).Order(StringComparer.Ordinal)];
            string key = string.Join('\0', [name, own, .. unseen]);
            if (!hashes.TryGetValue(key, out string? hash))
            {
                Closure? all = closure;
                if (unseen.Length > 0)
                {
                    all = closure.Copy();
                    foreach (string file in unseen)
                    {
                        if (TypesOf(file) is not { } types)
                        {
                            all = null;
                            break;
                        }

                        foreach (TypeDefinition type in types)
                        {
                            all.HandOver(_graph.IdOf(type));
                        }
                    }

                    all?.Finish();
                }

                hashes[key] = hash = Fingerprint(all, forAll);
            }

            result[i] = hash;
        }

        return result;
    }

    /// <summary>
    /// True when one test of the class cannot leave something behind for the next one in the class: then the code of the other tests does not count
    /// for it. The class has no static field that can change, no object that its tests share, and no test that waits for another.
    /// </summary>
    private bool TestsAreApart(TypeDefinition type)
    {
        for (TypeDefinition? t = type; t is not null; t = _graph.BaseOf(t))
        {
            // NUnit runs all tests of a class on one instance, unless told otherwise.
            bool oneInstance = t.Module.AssemblyReferences.Any(r => r.Name.StartsWith("nunit", StringComparison.OrdinalIgnoreCase));
            // F# keeps the values of a module somewhere else, behind static properties.
            bool module = t.HasCustomAttributes && t.CustomAttributes.Any(a => a.AttributeType.Name == "CompilationMappingAttribute");
            if (t.Fields.Any(f => !f.HasConstant && (f.IsStatic || oneInstance) && !(f.IsInitOnly && IsPlain(f.FieldType)))
                || t.Properties.Any(p => (module && !(p.SetMethod is null && IsPlain(p.PropertyType))) || (p.HasCustomAttributes && p.CustomAttributes.Any(a => a.AttributeType.Name.Contains("DataSource", StringComparison.Ordinal))))
                || t.Methods.Any(m => (m is { IsConstructor: true, IsStatic: false } && m.Parameters.Any(p => p.ParameterType.Name != "ITestOutputHelper"))
                    || (m.HasCustomAttributes && m.CustomAttributes.Any(a => a.AttributeType.Name.Split('`')[0] is "DependsOnAttribute" or "OrderAttribute" or "NotInParallelAttribute"))))
            {
                return false;
            }
        }

        return true;

        static bool IsPlain(Mono.Cecil.TypeReference type) => type.IsPrimitive || type.FullName == "System.String";
    }

    /// <summary>What counts for every test: set-up code, and types of the test project that no test names, which a framework may find.</summary>
    private Closure ForAll(IReadOnlySet<string> testClasses, Dictionary<string, Closure> closures, IReadOnlyCollection<string> staticFiles, out bool unknown)
    {
        unknown = false;
        var all = new Closure(_graph);
        foreach (int id in _forAll)
        {
            all.HandOver(id);
        }

        HashSet<TypeDefinition> classes = [.. testClasses.Select(_graph.Find).OfType<TypeDefinition>()];
        foreach ((int id, CodeGraph.Node node) in _graph.Nodes.Index())
        {
            // TUnit's generated registrations name every test; the tests' own attributes say the same.
            if (node.Type.FullName.StartsWith("TUnit.", StringComparison.Ordinal) || node.Type.FullName.Contains("TUnit_", StringComparison.Ordinal))
            {
                continue;
            }

            bool inTests = node.Type.Module.Assembly.Name.Name == _application;
            if (node.Method is { } method)
            {
                if ((method.HasCustomAttributes && method.CustomAttributes.Any(a => s_setUp.Contains(a.AttributeType.GetElementType().Name.Split('`')[0]))) || method == node.Type.Module.EntryPoint)
                {
                    all.Use(id);
                }
            }
            else if (inTests && !classes.Contains(node.Type) && !closures.Values.Any(c => c.Contains(id)) && !IsInside(node.Type, classes))
            {
                all.HandOver(id);
            }
        }

        foreach (string file in staticFiles.Where(f => !closures.Values.Any(c => Sees(f, c, null))))
        {
            if (TypesOf(file) is not { } types)
            {
                unknown = true;
                break;
            }

            foreach (TypeDefinition type in types)
            {
                all.HandOver(_graph.IdOf(type));
            }
        }

        all.Finish();
        return all;
    }

    private static bool IsInside(TypeDefinition type, HashSet<TypeDefinition> classes)
    {
        for (TypeDefinition? outer = type.DeclaringType; outer is not null; outer = outer.DeclaringType)
        {
            if (classes.Contains(outer))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The hash of what two closures reach; without the first, of all of the application.</summary>
    private string? Fingerprint(Closure? test, Closure forAll)
    {
        Reach reach = forAll.Reach | (test?.Reach ?? _graph.Nodes.Aggregate(Reach.None, (r, n) => r | n.Reach));
        if (reach.HasFlag(Reach.Outside))
        {
            return null;
        }

        string code = test is null || reach.HasFlag(Reach.AnyCode) ? _whole.Value : Hash([.. test.Hashes(), "", .. forAll.Hashes()]);
        if (!reach.HasFlag(Reach.Files))
        {
            return Hash([_common, code]);
        }

        return _files() is { } files ? Hash([_common, code, files]) : null;
    }

    private bool Sees(string file, Closure closure, Closure? forAll) =>
        closure.Reach.HasFlag(Reach.AnyCode) || (TypesOf(file) is { } types && types.All(t => closure.Contains(_graph.IdOf(t)) || forAll?.Contains(_graph.IdOf(t)) == true));

    /// <summary>The types with code from a source file, or null when the symbols do not name the file.</summary>
    private HashSet<TypeDefinition>? TypesOf(string file) => _typesByFile.Value.GetValueOrDefault(Normal(file));

    private static string Normal(string file) => file.Replace('\\', '/').ToUpperInvariant();

    private Dictionary<string, HashSet<TypeDefinition>> TypesByFile()
    {
        var files = new Dictionary<string, HashSet<TypeDefinition>>(StringComparer.Ordinal);
        foreach (ModuleDefinition module in _modules)
        {
            string symbols = Path.ChangeExtension(Path.Combine(_directory, module.Name), ".pdb");
            if (!File.Exists(symbols))
            {
                continue;
            }

            using MetadataReaderProvider provider = MetadataReaderProvider.FromPortablePdbStream(new MemoryStream(File.ReadAllBytes(symbols)));
            MetadataReader reader = provider.GetMetadataReader();
            var byToken = module.GetTypes().SelectMany(t => t.Methods).ToDictionary(m => m.MetadataToken.RID, m => m.DeclaringType);
            foreach (MethodDebugInformationHandle handle in reader.MethodDebugInformation)
            {
                MethodDebugInformation information = reader.GetMethodDebugInformation(handle);
                if (information.SequencePointsBlob.IsNil || !byToken.TryGetValue((uint)MetadataTokensRow(handle), out TypeDefinition? type))
                {
                    continue;
                }

                IEnumerable<DocumentHandle> documents = information.Document.IsNil ? information.GetSequencePoints().Select(p => p.Document).Distinct() : [information.Document];
                // The written type: which lambda of it ran is not known.
                TypeDefinition written = type;
                while (written.DeclaringType is { } outer && written.Name.StartsWith('<'))
                {
                    written = outer;
                }

                foreach (DocumentHandle document in documents)
                {
                    string name = Normal(reader.GetString(reader.GetDocument(document).Name));
                    if (!files.TryGetValue(name, out HashSet<TypeDefinition>? types))
                    {
                        files.Add(name, types = []);
                    }

                    types.Add(written);
                }
            }
        }

        return files;
    }

    private static int MetadataTokensRow(MethodDebugInformationHandle handle) => System.Reflection.Metadata.Ecma335.MetadataTokens.GetRowNumber(handle);

    private static string Hash(IEnumerable<string> parts)
    {
        MutantKeyBuilder hash = MutantKeyBuilder.Create();
        foreach (string part in parts)
        {
            hash.Append(part);
        }

        return hash.Build().ToString();
    }

    /// <summary>Everything that can run once some types and methods are used.</summary>
    private sealed class Closure(CodeGraph graph)
    {
        private readonly HashSet<int> _used = [];
        private readonly HashSet<int> _handedOver = [];
        private readonly Stack<int> _left = new();

        public Reach Reach { get; private set; }

        public bool Contains(int id) => _used.Contains(id);

        public Closure Copy()
        {
            var copy = new Closure(graph) { Reach = Reach };
            copy._used.UnionWith(_used);
            copy._handedOver.UnionWith(_handedOver);
            return copy;
        }

        public void Use(int id)
        {
            if (_used.Add(id))
            {
                _left.Push(id);
            }
        }

        /// <summary>A library gets the type: every member of it, of its bases and of what it holds may be used.</summary>
        /// <param name="id">The type.</param>
        /// <param name="without">The names of methods that do not count, unless something else uses them.</param>
        public void HandOver(int id, HashSet<string>? without = null)
        {
            var types = new Stack<int>([id]);
            while (types.TryPop(out int type))
            {
                if (!_handedOver.Add(type))
                {
                    continue;
                }

                Use(type);
                CodeGraph.Node node = graph.Nodes[type];
                foreach (MethodDefinition method in node.Type.Methods.Where(m => without?.Contains(m.Name) != true))
                {
                    Use(graph.IdOf(method));
                }

                foreach (int held in node.Holds)
                {
                    types.Push(held);
                }

                if (graph.BaseOf(node.Type) is { } parent)
                {
                    types.Push(graph.IdOf(parent));
                }
            }
        }

        public void Finish()
        {
            while (_left.TryPop(out int id))
            {
                CodeGraph.Node node = graph.Nodes[id];
                Reach |= node.Reach;
                foreach (int used in node.Uses)
                {
                    Use(used);
                }

                foreach (int type in node.HandsOver)
                {
                    HandOver(type);
                }

                if (node.Method is null)
                {
                    foreach (int method in node.CalledByLibraries)
                    {
                        Use(method);
                    }

                    foreach ((int declared, int implementation) in node.Implementations)
                    {
                        if (_used.Contains(declared))
                        {
                            Use(implementation);
                        }
                    }
                }
                else
                {
                    foreach (int type in node.ImplementedIn)
                    {
                        if (_used.Contains(type))
                        {
                            foreach ((int declared, int implementation) in graph.Nodes[type].Implementations)
                            {
                                if (declared == id)
                                {
                                    Use(implementation);
                                }
                            }
                        }
                    }
                }
            }
        }

        public IEnumerable<string> Hashes() => _used.Select(id => graph.Nodes[id].Hash).Order(StringComparer.Ordinal);
    }
}
