using ArchUnitNET.Fluent;
using ArchUnitNET.Loader;
using Bank.Application;
using static ArchUnitNET.Fluent.ArchRuleDefinition;

namespace Bank.Architecture.Tests;

/// <summary>Where things live and what they are called, with ArchUnitNET.</summary>
public sealed class NamingTests
{
    private static readonly ArchUnitNET.Domain.Architecture Application = new ArchLoader().LoadAssemblies(typeof(ProductRequest).Assembly).Build();

    [Fact]
    public void Month_end_participants_are_services() =>
        Check(Classes().That().ImplementInterface(typeof(IMonthEndParticipant)).Should().HaveNameEndingWith("Service"));

    [Fact]
    public void Validators_derive_from_the_validator_base() =>
        Check(Classes().That().HaveNameEndingWith("Validator").Should().BeAssignableTo(typeof(Validator<>)));

    [Fact]
    public void Interfaces_start_with_an_I() => Check(Interfaces().Should().HaveNameStartingWith("I"));

    [Fact]
    public void Products_live_in_their_own_namespace() =>
        Check(Classes().That().HaveNameEndingWith("Calculator").Should().NotResideInNamespace("Bank.Application"));

    private static void Check(IArchRule rule) => Assert.True(rule.HasNoViolations(Application), rule.Description);
}
