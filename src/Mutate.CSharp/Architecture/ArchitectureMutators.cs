using MutateNet.Core;

namespace MutateNet.CSharp.Architecture;

/// <summary>The mutators whose mutants break a design rule instead of behaviour. Only architecture tests can kill them.</summary>
internal static class ArchitectureMutators
{
    public const string ReverseDependency = "arch.reverse-dependency";
    public const string SiblingDependency = "arch.sibling-dependency";
    public const string Unseal = "arch.unseal";
    public const string MakePublic = "arch.make-public";
    public const string DropSuffix = "arch.drop-suffix";
    public const string MoveNamespace = "arch.move-namespace";
    public const string SkipLayer = "arch.skip-layer";
    public const string PeerDependency = "arch.peer-dependency";
    public const string DependentDependency = "arch.dependent-dependency";
    public const string PackageDependency = "arch.package-dependency";
    public const string DropInterfacePrefix = "arch.drop-interface-prefix";
    public const string MakeMutable = "arch.make-mutable";
    public const string RemoveAttribute = "arch.remove-attribute";

    public static IReadOnlyList<MutatorDescriptor> Descriptors { get; } =
    [
        Default(ReverseDependency, "namespace B uses A → A also uses B (a layer depends on the one above it)"),
        Default(SiblingDependency, "a type uses a project of the solution that is unrelated to its own project"),
        Default(Unseal, "sealed class → class"),
        Default(MakePublic, "internal type → public type"),
        Default(DropSuffix, "AccountService → Account, for a suffix that several types share"),
        Default(MoveNamespace, "a type with a shared suffix moves to the parent namespace"),
        Strong(SkipLayer, "namespace A uses B and B uses C → A also uses C (a layer is skipped)"),
        Strong(PeerDependency, "namespaces A and B both use C, but not each other → A uses B (two features or two adapters get tied)"),
        Strong(DependentDependency, "a type uses a project that depends on its own project"),
        Strong(PackageDependency, "a type uses a package that only other projects of the solution use"),
        Strong(DropInterfacePrefix, "IContractRepository → ContractRepository"),
        Strong(MakeMutable, "a readonly field of an immutable type → not readonly"),
        Strong(RemoveAttribute, "an attribute that several types carry is removed from one"),
    ];

    private static MutatorDescriptor Default(string id, string description) => new(id, "architecture", description);

    private static MutatorDescriptor Strong(string id, string description) => new(id, "architecture", description) { Profile = MutatorProfile.Strong };
}
