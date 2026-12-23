using Bank.Application;
using Bank.Domain;
using Bank.Infrastructure;
using NetArchTest.Rules;

namespace Bank.Architecture.Tests;

/// <summary>What the layers and product modules may use, with NetArchTest.</summary>
public sealed class LayerTests
{
    private static readonly string[] Modules =
    [
        "Savings", "Checking", "TermDeposit", "Rewards", "Mortgage", "PersonalLoan",
        "CarLoan", "CreditCard", "Payments", "Fraud", "ForeignExchange", "Compliance",
    ];

    public static TheoryData<string> ProductModules => [.. Modules];

    private static Types Application => Types.InAssembly(typeof(ProductRequest).Assembly);

    [Fact]
    public void The_domain_uses_no_other_layer() =>
        Check(Types.InAssembly(typeof(Account).Assembly).ShouldNot().HaveDependencyOnAny("Bank.Application", "Bank.Infrastructure"));

    [Fact]
    public void The_application_does_not_use_the_infrastructure() =>
        Check(Application.ShouldNot().HaveDependencyOnAny("Bank.Infrastructure", "Microsoft.AspNetCore"));

    [Theory]
    [MemberData(nameof(ProductModules))]
    public void Product_modules_do_not_use_each_other(string module) =>
        Check(Application.That().ResideInNamespace($"Bank.Application.{module}")
            .ShouldNot().HaveDependencyOnAny([.. Modules.Where(m => m != module).Select(m => $"Bank.Application.{m}")]));

    [Fact]
    public void Services_validators_and_calculators_are_sealed() =>
        Check(Application.That().HaveNameEndingWith("Service").Or().HaveNameEndingWith("Calculator").Or().HaveNameEndingWith("RequestValidator").Should().BeSealed());

    [Fact]
    public void The_infrastructure_implements_the_ports_of_the_application() =>
        Check(Types.InAssembly(typeof(Clock).Assembly).That().ImplementInterface(typeof(IContractRepository)).Should().HaveNameEndingWith("Repository"));

    private static void Check(ConditionList rule)
    {
        NetArchTest.Rules.TestResult result = rule.GetResult();
        Assert.True(result.IsSuccessful, string.Join(", ", result.FailingTypeNames ?? []));
    }
}
