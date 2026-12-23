using NetArchTest.Rules;
using Shop.Domain;

namespace Shop.Rules.Tests;

/// <summary>Rules on VSTest with NUnit: one with NetArchTest, one with plain reflection.</summary>
public class RuleTests
{
    [Test]
    public void Infrastructure_is_internal_but_for_its_entry_point()
    {
        var result = Types.InAssembly(typeof(Order).Assembly)
            .That().ResideInNamespace("Shop.Infrastructure").And().DoNotHaveName("Repositories")
            .ShouldNot().BePublic().GetResult();
        Assert.That(result.IsSuccessful, Is.True);
    }

    // Nothing here says "architecture test": run with --architecture-tests "Name~Reflection".
    [Test]
    public void Reflection_finds_only_sealed_domain_types()
    {
        IEnumerable<Type> open = typeof(Order).Assembly.GetTypes().Where(t => t.Namespace == "Shop.Domain" && !t.IsSealed);
        Assert.That(open, Is.Empty);
    }
}
