namespace MutateNet.Core.Tests;

public sealed class TestFilterTests
{
    private static readonly TestInfo s_add = new(
        "MyApp.Tests.Orders.OrderTests.Totals_add_up",
        "MyApp.Tests.Orders.OrderTests.Totals_add_up",
        [new("Category", "Fast"), new("Owner", "billing")],
        "MyApp.Tests.Orders.OrderTests",
        "Totals_add_up");

    private static readonly TestInfo s_slow = new(
        "MyApp.Tests.Billing.InvoiceTests.Prints_an_invoice",
        "Prints an invoice",
        [new("Category", "Slow")],
        "MyApp.Tests.Billing.InvoiceTests",
        "Prints_an_invoice");

    // MSTest and NUnit categories reach MTP as a key with no value.
    private static readonly TestInfo s_mstest = new(
        "MyApp.Tests.Shipping.ShippingTests.Ships",
        "Ships",
        [new("Integration", "")],
        "MyApp.Tests.Shipping.ShippingTests",
        "Ships");

    private static readonly TestInfo[] s_all = [s_add, s_slow, s_mstest];

    private static string[] Selected(string expression) =>
        [.. s_all.Where(TestFilter.Parse(expression).Matches).Select(t => t.MethodName!)];

    [Theory]
    [InlineData("FullyQualifiedName~Orders", "Totals_add_up")]
    [InlineData("FullyQualifiedName=MyApp.Tests.Orders.OrderTests.Totals_add_up", "Totals_add_up")]
    [InlineData("fullyqualifiedname=myapp.tests.orders.ordertests.totals_add_up", "Totals_add_up")]
    [InlineData("FullyQualifiedName!~Orders", "Prints_an_invoice,Ships")]
    [InlineData("FullyQualifiedName!=MyApp.Tests.Shipping.ShippingTests.Ships", "Totals_add_up,Prints_an_invoice")]
    [InlineData("Name=Prints an invoice", "Prints_an_invoice")]
    [InlineData("Name=Prints_an_invoice", "Prints_an_invoice")]
    [InlineData("DisplayName~invoice", "Prints_an_invoice")]
    [InlineData("ClassName=MyApp.Tests.Billing.InvoiceTests", "Prints_an_invoice")]
    [InlineData("Category=Fast", "Totals_add_up")]
    [InlineData("TestCategory=Integration", "Ships")]
    [InlineData("Category!=Slow", "Totals_add_up,Ships")]
    [InlineData("Owner=billing", "Totals_add_up")]
    [InlineData("Owner!=billing", "Prints_an_invoice,Ships")]
    [InlineData("Category=Fast|Category=Slow", "Totals_add_up,Prints_an_invoice")]
    [InlineData("FullyQualifiedName~MyApp&Category!=Slow&Name!=Ships", "Totals_add_up")]
    [InlineData("Category=Slow|Category=Fast&Owner=nobody", "Prints_an_invoice")]
    [InlineData("(Category=Slow|Category=Fast)&FullyQualifiedName~Billing", "Prints_an_invoice")]
    [InlineData("!(FullyQualifiedName~Orders)", "Prints_an_invoice,Ships")]
    [InlineData(" Category = Fast | Name = Ships ", "Totals_add_up,Ships")]
    [InlineData("FullyQualifiedName=MyApp.Tests.Orders.*", "Totals_add_up")]
    [InlineData("MyApp.Tests.Orders.*", "Totals_add_up")]
    [InlineData("MyApp.Tests.Orders.*, MyApp.Tests.Shipping.*", "Totals_add_up,Ships")]
    [InlineData("*InvoiceTests.Prints_?n_invoice", "Prints_an_invoice")]
    [InlineData("Billing", "Prints_an_invoice")]
    public void Selects_the_tests_dotnet_test_filter_would(string expression, string expected)
    {
        Assert.Equal(expected.Split(','), Selected(expression));
    }

    [Fact]
    public void A_backslash_escapes_operators_in_a_value()
    {
        var test = new TestInfo("Ns.C.M", "M(a|b)", []);

        Assert.True(TestFilter.Parse(@"DisplayName=M\(a\|b\)").Matches(test));
        Assert.False(TestFilter.Parse(@"DisplayName=M\(a\|c\)").Matches(test));
    }

    [Theory]
    [InlineData("", "empty")]
    [InlineData("   ", "empty")]
    [InlineData("(Category=Fast", "not closed")]
    [InlineData("Category=Fast)", "no '('")]
    [InlineData("Category=Fast&", "missing")]
    [InlineData("|Category=Fast", "missing")]
    [InlineData("=Fast", "property name is missing")]
    [InlineData("Full Name=Fast", "not a property name")]
    [InlineData("Name=Method(int)", "escape it")]
    public void A_malformed_filter_says_what_is_wrong(string expression, string problem)
    {
        Assert.False(TestFilter.TryParse(expression, out TestFilter? filter, out string? error));
        Assert.Null(filter);
        Assert.Contains(problem, error, StringComparison.Ordinal);
    }

    [Fact]
    public void Two_filters_select_what_both_select()
    {
        TestFilter both = TestFilter.Parse("Category=Fast|Category=Slow").CombineWith(TestFilter.Parse("Name~Prints"));

        Assert.Multiple(
            () => both.Expression.ShouldBe("(Category=Fast|Category=Slow)&(Name~Prints)"),
            () => s_all.Where(both.Matches).Select(t => t.MethodName!).ShouldBe(["Prints_an_invoice"]),
            () => Selected(both.Expression).ShouldBe(["Prints_an_invoice"]),
            () => Should.Throw<ArgumentNullException>(() => both.CombineWith(null!)).ParamName.ShouldBe("other"));
    }
}
