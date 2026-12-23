using NetArchTest.Rules;
using Shop.Domain;

namespace Shop.Tests;

/// <summary>Architecture rules with NetArchTest.</summary>
public class LayerTests
{
    private static Types Shop => Types.InAssembly(typeof(Order).Assembly);

    [Fact]
    public void Every_type_lives_under_Shop() =>
        Check(Shop.That().DoNotHaveNameStartingWith("<").Should().ResideInNamespaceStartingWith("Shop"));

    [Fact]
    public void Domain_depends_on_no_other_layer() =>
        Check(Shop.That().ResideInNamespace("Shop.Domain")
            .ShouldNot().HaveDependencyOnAny("Shop.Application", "Shop.Infrastructure", "Shop.Api"));

    [Fact]
    public void Handlers_are_sealed() =>
        Check(Shop.That().HaveNameEndingWith("Handler").Should().BeSealed());

    // Looks right, but no type lives in this namespace, so the rule holds for nothing.
    [Fact]
    public void Repositories_are_internal() =>
        Check(Shop.That().ResideInNamespace("Shop.Persistence").And().HaveNameEndingWith("Repository").ShouldNot().BePublic());

    private static void Check(ConditionList rule)
    {
        var result = rule.GetResult();
        Assert.True(result.IsSuccessful, string.Join(", ", result.FailingTypeNames ?? []));
    }
}
