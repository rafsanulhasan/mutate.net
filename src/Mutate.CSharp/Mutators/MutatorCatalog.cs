using Microsoft.CodeAnalysis.CSharp;
using MutateNet.Core;
using MutateNet.CSharp.Mutators.Blazor;
using MutateNet.CSharp.Mutators.Playwright;
using MutateNet.CSharp.Mutators.Property;
using MutateNet.CSharp.Mutators.Reactive;
using MutateNet.CSharp.Mutators.RazorPages;
using MutateNet.CSharp.Mutators.Store;
using MutateNet.CSharp.Mutators.Strong;

namespace MutateNet.CSharp.Mutators;

/// <summary>Every C# mutator, indexed by the syntax kinds it inspects so the walk does one table lookup per node.</summary>
internal sealed class MutatorCatalog
{
    private readonly IMutator[][] _byKind;

    public MutatorCatalog(IEnumerable<IMutator> mutators)
    {
        Mutators = [.. mutators];
        int maxKind = 0;
        foreach (IMutator mutator in Mutators)
        {
            foreach (SyntaxKind kind in mutator.Kinds)
            {
                maxKind = Math.Max(maxKind, (int)kind);
            }
        }

        var lists = new List<IMutator>?[maxKind + 1];
        foreach (IMutator mutator in Mutators)
        {
            foreach (SyntaxKind kind in mutator.Kinds)
            {
                (lists[(int)kind] ??= []).Add(mutator);
            }
        }

        _byKind = new IMutator[lists.Length][];
        for (int i = 0; i < lists.Length; i++)
        {
            _byKind[i] = lists[i] is { } list ? [.. list] : [];
        }

        Descriptors = [.. Mutators.SelectMany(m => m.Descriptors).OrderBy(d => d.Id, StringComparer.Ordinal)];
    }

    /// <summary>
    /// Every C# mutator: the default ones, then the opt-in ones of the stronger profiles (their descriptors carry
    /// the profile; <see cref="MutatorSelection"/> decides which run).
    /// </summary>
    public static MutatorCatalog Default { get; } = new(
    [
        new BinaryExpressionMutator(),
        new BooleanLiteralMutator(),
        new UnaryMutator(),
        new AssignmentMutator(),
        new StringMutator(),
        new StringMethodMutator(),
        new LinqMutator(),
        new StatementMutator(),
        new ConditionMutator(),
        new BlockMutator(),
        new PatternMutator(),
        new InitializerMutator(),
        new MethodSwapMutator(),
        new AsyncMutator(),
        new ParallelTaskMutator(),
        new CheckedMutator(),
        new RegexMutator(),

        // Opt-in: --mutator-profile strong|all or --include-mutator.
        new RelationalMatrixMutator(),
        new ConstantMutator(),
        new SwitchArmMutator(),
        new WithExpressionMutator(),
        new DateTimeMutator(),
        new StringComparisonMutator(),
        new CultureMutator(),
        new OptionalArgumentMutator(),
        new ReturnValueMutator(),
        new ExceptionMutator(),

        // For FsCheck and CsCheck tests: on when the test projects hold such tests (TestLibraryMutators).
        new AlgebraMutator(),
        new StatefulMutator(),
        new MetamorphicMutator(),
        new SpecificationMutator(),
        new ParallelMutator(),
        new EqualityMutator(),
        new RegressionMutator(),
        new PerformanceMutator(),

        // Blazor components: C# in any file, then the markup of .razor files.
        new ComponentMutator(),
        new RazorMarkupMutator(),

        // Razor Pages: their handlers, then the markup of .cshtml files, MVC views included.
        new PageHandlerMutator(),
        new ViewMutator(),

        // Code that uses Playwright, then what its tests see of an app: on when the test projects use it (TestLibraryMutators).
        new PlaywrightApiMutator(),
        new ServerMutator(),
        new PageMutator(),

        // Streams of System.Reactive, R3 and ReactiveUI, and ReactiveUI's view models.
        new RxMutator(),
        new ReactiveUIMutator(),
        new ReactiveUIBindingMutator(),
        // Fluxor stores: reducers, then dispatching, effects and middleware.
        new ReducerMutator(),
        new DispatchMutator(),
    ]);

    public IReadOnlyList<IMutator> Mutators { get; }

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; }

    public IMutator[] For(SyntaxKind kind) => (uint)kind < (uint)_byKind.Length ? _byKind[(int)kind] : [];
}
