using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MutateNet.Core;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace MutateNet.CSharp.Mutators.Property;

/// <summary>
/// For parallel (linearizability) tests: takes synchronization away. The replacements call <c>PropertyMutants</c> in
/// the runtime, which holds the race window open until a second thread arrives, so that the verdict says whether the
/// tests run the code on several threads and not whether they were lucky.
/// </summary>
internal sealed class ParallelMutator : IMutator
{
    private static readonly MutatorDescriptor s_lock = PropertyMutator.Descriptor("parallel.remove-lock", "lock (x) { ... } → { ... }, for a section that changes something (fails when two threads are inside)");
    private static readonly MutatorDescriptor s_interlocked = PropertyMutator.Descriptor("parallel.interlocked-to-plain", "Interlocked.Increment(ref x) and the like → a plain read, then a write");
    private static readonly MutatorDescriptor s_dictionary = PropertyMutator.Descriptor("parallel.check-then-act", "ConcurrentDictionary GetOrAdd, AddOrUpdate and TryAdd → a lookup, then a write");

    private static readonly HashSet<string> s_interlockedMethods = ["Increment", "Decrement", "Add", "Exchange", "CompareExchange"];

    // Calls that only read. Anything else may change the object it is called on.
    private static readonly HashSet<string> s_readers = new(StringComparer.Ordinal)
    {
        "Contains", "ContainsKey", "ContainsValue", "TryGetValue", "TryPeek", "Peek", "ToArray", "ToList", "ToDictionary", "ToHashSet", "ToString", "GetHashCode", "Equals",
        "Count", "Any", "All", "First", "FirstOrDefault", "Last", "LastOrDefault", "Single", "SingleOrDefault", "Sum", "Min", "Max", "Select", "Where", "OrderBy",
        "OrderByDescending", "IndexOf", "BinarySearch", "Find", "Exists", "AsReadOnly", "GetEnumerator", "ElementAt",
    };

    public IReadOnlyList<MutatorDescriptor> Descriptors { get; } = [s_lock, s_interlocked, s_dictionary];

    public IReadOnlyList<SyntaxKind> Kinds { get; } = [SyntaxKind.LockStatement, SyntaxKind.InvocationExpression];

    // The replacements call the runtime, which the original compilation does not hold; each helper returns what the
    // method it stands in for returns.
    public bool RequiresTypeCheck => false;

    public void Mutate(SyntaxNode node, SemanticModel model, List<MutationCandidate> output, CancellationToken cancellationToken)
    {
        if (node is LockStatementSyntax section)
        {
            if (ChangesState(section.Statement, model, cancellationToken))
            {
                StatementSyntax unlocked = UsingStatement(null, Helper("Unlock", [Argument(section.Expression.WithoutTrivia())]), section.Statement);
                output.Add(new(section, unlocked, s_lock.Id, s_lock.Description));
            }

            return;
        }

        var invocation = (InvocationExpressionSyntax)node;
        if (PropertyMutator.IsConditional(invocation)
            || invocation.ArgumentList.Arguments.Any(a => a.NameColon is not null)
            || model.GetSymbolInfo(invocation, cancellationToken).Symbol is not IMethodSymbol method)
        {
            return;
        }

        switch (PropertyMutator.MetadataName(method.ContainingType))
        {
            case "System.Threading.Interlocked" when s_interlockedMethods.Contains(method.Name) && IsSupported(method):
                output.Add(new(invocation, Helper(method.Name, invocation.ArgumentList.Arguments), s_interlocked.Id, s_interlocked.Description));
                break;
            case "System.Collections.Concurrent.ConcurrentDictionary`2"
                when invocation.Expression is MemberAccessExpressionSyntax access
                    && (method.Name, method.Parameters.Length, method.TypeParameters.Length) is ("GetOrAdd", 2, 0) or ("AddOrUpdate", 3, 0) or ("TryAdd", 2, 0):
                output.Add(new(
                    invocation,
                    Helper(method.Name, [Argument(access.Expression.WithoutTrivia()), .. invocation.ArgumentList.Arguments]),
                    s_dictionary.Id,
                    s_dictionary.Description));
                break;
        }
    }

    /// <summary>The arithmetic helpers exist for the four integer types; exchanges are generic (small integers aside, whose literals would not infer).</summary>
    private static bool IsSupported(IMethodSymbol method) => method.Name is "Exchange" or "CompareExchange"
        ? method.Parameters[0].Type.SpecialType is not (SpecialType.System_Byte or SpecialType.System_SByte or SpecialType.System_Int16 or SpecialType.System_UInt16 or SpecialType.System_Object)
        : method.Parameters[0].Type.SpecialType is SpecialType.System_Int32 or SpecialType.System_Int64 or SpecialType.System_UInt32 or SpecialType.System_UInt64;

    /// <summary>
    /// True when the section writes to something other than its own locals, or calls a method that may. Two threads that
    /// only read do each other no harm, so removing such a lock says nothing.
    /// </summary>
    private static bool ChangesState(StatementSyntax body, SemanticModel model, CancellationToken cancellationToken)
    {
        bool IsShared(ExpressionSyntax target) => target switch
        {
            IdentifierNameSyntax name => model.GetSymbolInfo(name, cancellationToken).Symbol is not ILocalSymbol local
                || !local.DeclaringSyntaxReferences.Any(r => body.Span.Contains(r.Span)),
            TupleExpressionSyntax tuple => tuple.Arguments.Any(a => IsShared(a.Expression)),
            DeclarationExpressionSyntax => false,
            _ => true,
        };

        foreach (SyntaxNode node in body.DescendantNodes())
        {
            switch (node)
            {
                case AssignmentExpressionSyntax { Parent: not InitializerExpressionSyntax } assignment when IsShared(assignment.Left):
                case PostfixUnaryExpressionSyntax postfix when !postfix.IsKind(SyntaxKind.SuppressNullableWarningExpression) && IsShared(postfix.Operand):
                case PrefixUnaryExpressionSyntax prefix when prefix.Kind() is SyntaxKind.PreIncrementExpression or SyntaxKind.PreDecrementExpression && IsShared(prefix.Operand):
                    return true;
                case InvocationExpressionSyntax invocation when model.GetSymbolInfo(invocation, cancellationToken).Symbol is IMethodSymbol method
                    && !s_readers.Contains(method.Name) && method.ContainingType.SpecialType == SpecialType.None
                    && PropertyMutator.MetadataName(method.ContainingType) is not ("System.Math" or "System.MathF"):
                    return true;
            }
        }

        return false;
    }

    private static InvocationExpressionSyntax Helper(string method, IEnumerable<ArgumentSyntax> arguments) =>
        InvocationExpression(ParseExpression("global::MutateNet.Runtime.PropertyMutants." + method), ArgumentList(SeparatedList(arguments)));
}
