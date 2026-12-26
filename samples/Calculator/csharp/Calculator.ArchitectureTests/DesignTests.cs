using Calculator.Store;
using NetArchTest.Rules;
using Shouldly;

namespace Calculator.ArchitectureTests;

/// <summary>The design of the calculator and its store, with NetArchTest.</summary>
public sealed class DesignTests
{
    private static Types Calculator => Types.InAssembly(typeof(CalculatorSession).Assembly);

    private static Types Store => Types.InAssembly(typeof(CalculatorState).Assembly);

    [Fact]
    public void The_calculator_does_not_know_its_store() =>
        Check(Calculator.ShouldNot().HaveDependencyOnAny("Calculator.Store", "Fluxor"));

    [Fact]
    public void Classes_of_the_calculator_are_sealed() =>
        Check(Calculator.That().AreClasses().Should().BeSealed());

    [Fact]
    public void Actions_are_sealed() =>
        Check(Store.That().HaveNameEndingWith("Action").Should().BeSealed());

    private static void Check(ConditionList rule)
    {
        NetArchTest.Rules.TestResult result = rule.GetResult();
        (result.FailingTypeNames ?? []).ShouldBeEmpty();
        result.IsSuccessful.ShouldBeTrue();
    }
}
