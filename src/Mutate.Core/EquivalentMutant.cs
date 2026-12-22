namespace MutateNet.Core;

/// <summary>
/// A mutant that was generated but not placed, because a filter proved it cannot change behaviour (an
/// equivalent mutant). It has no id and no status: it is listed for transparency, and counted in the report.
/// </summary>
/// <param name="FilePath">The source file, relative to the project directory where possible.</param>
/// <param name="Line">The 1-based line of the original code.</param>
/// <param name="MutatorId">The mutator that proposed it.</param>
/// <param name="FilterId">The filter that proved it equivalent, such as <c>equivalent.arithmetic-identity</c>.</param>
/// <param name="OriginalText">The original code text.</param>
/// <param name="ReplacementText">The replacement code text.</param>
public sealed record EquivalentMutant(string FilePath, int Line, string MutatorId, string FilterId, string OriginalText, string ReplacementText);
