using ArchUnitNET.Domain;
using ArchUnitNET.Fluent;
using ArchUnitNET.Loader;
using Shop.Api;
using static ArchUnitNET.Fluent.ArchRuleDefinition;

namespace Shop.Tests;

/// <summary>Architecture rules with ArchUnitNET.</summary>
public class NamingTests
{
    private static readonly Architecture s_shop = new ArchLoader().LoadAssemblies(typeof(OrderEndpoints).Assembly).Build();

    [Fact]
    public void Types_in_the_handlers_namespace_are_named_Handler() =>
        Check(Classes().That().ResideInNamespace("Shop.Application.Handlers").Should().HaveNameEndingWith("Handler"));

    [Fact]
    public void Handlers_live_in_the_handlers_namespace() =>
        Check(Classes().That().HaveNameEndingWith("Handler").Should().ResideInNamespace("Shop.Application.Handlers"));

    [Fact]
    public void The_api_does_not_use_the_infrastructure() =>
        Check(Types().That().ResideInNamespace("Shop.Api").Should().NotDependOnAny(Types().That().ResideInNamespace("Shop.Infrastructure")));

    private static void Check(IArchRule rule) => Assert.True(rule.HasNoViolations(s_shop), rule.Description);
}
