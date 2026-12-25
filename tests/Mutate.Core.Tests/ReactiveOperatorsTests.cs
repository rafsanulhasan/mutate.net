using System.Text;

namespace MutateNet.Core.Tests;

/// <summary>The rx.* mutators that C# and F# share.</summary>
public sealed class ReactiveOperatorsTests
{
    [Fact]
    public void Every_operator_and_what_it_becomes()
    {
        var text = new StringBuilder();
        foreach ((MutatorDescriptor descriptor, (string From, string To)[] names) in ReactiveOperators.Swaps)
        {
            text.Append(Line(descriptor)).Append(" | ").AppendJoin(", ", names.Select(n => $"{n.From} > {n.To}")).Append('\n');
        }

        foreach ((MutatorDescriptor descriptor, string[] names) in ReactiveOperators.Removals)
        {
            text.Append(Line(descriptor)).Append(" | ").AppendJoin(", ", names).Append('\n');
        }

        text.Append("all\n");
        foreach (MutatorDescriptor descriptor in ReactiveOperators.Descriptors)
        {
            text.Append(Line(descriptor)).Append('\n');
        }

        Approved.Matches("reactive-operators.txt", text.ToString());
    }

    private static string Line(MutatorDescriptor d) => $"{d.Id} | {d.Group} | {d.Profile} | {d.Description}";
}
