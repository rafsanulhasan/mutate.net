namespace MutateNet.Core;

/// <summary>
/// Mutants that cannot sit behind the run-time switch, because the tests they are for read the compiled assembly
/// instead of running it (architecture tests). Each one is a changed copy of the original assembly, made on demand.
/// </summary>
public interface IAssemblyVariants
{
    /// <summary>The file name of the assembly the variants replace.</summary>
    string AssemblyFileName { get; }

    /// <summary>The mutants that are variants of the assembly.</summary>
    IReadOnlyCollection<int> MutantIds { get; }

    /// <summary>
    /// Makes the assembly for <paramref name="mutantId"/> from the original at <paramref name="assemblyPath"/>, and its
    /// portable .pdb when the original has one. May be called for several mutants at once.
    /// </summary>
    (byte[] Assembly, byte[]? Symbols) Create(int mutantId, string assemblyPath);
}
