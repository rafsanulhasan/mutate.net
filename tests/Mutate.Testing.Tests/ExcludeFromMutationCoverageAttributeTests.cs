using System.Reflection;
using MutateNet.Testing;
using Shouldly;

namespace MutateNet.Testing.Tests;

[ExcludeFromMutationCoverage("arith.*", Reason = "shown in a test")]
public sealed class ExcludeFromMutationCoverageAttributeTests
{
    [Fact]
    public void It_holds_the_mutators_once_each()
    {
        ExcludeFromMutationCoverageAttribute attribute = Should.NotThrow(() => new ExcludeFromMutationCoverageAttribute("arith.*", "string.*", "arith.*")
        {
            Reason = "why",
            Scope = "type",
            Target = "~T:Bank.Domain.Money",
        });

        Assert.Multiple(
            () => attribute.Mutators.ShouldBe(["arith.*", "string.*"], ignoreOrder: true),
            () => attribute.Reason.ShouldBe("why"),
            () => attribute.Scope.ShouldBe("type"),
            () => attribute.Target.ShouldBe("~T:Bank.Domain.Money"),
            () => new ExcludeFromMutationCoverageAttribute().Mutators.ShouldBeEmpty());
    }

    [Fact]
    public void It_needs_the_names_not_null() =>
        Should.Throw<ArgumentNullException>(() => new ExcludeFromMutationCoverageAttribute(null!)).ParamName.ShouldBe("mutators");

    [Fact]
    public void The_compiler_leaves_it_out_of_the_assembly() =>
        typeof(ExcludeFromMutationCoverageAttributeTests).GetCustomAttributes<ExcludeFromMutationCoverageAttribute>().ShouldBeEmpty();
}
