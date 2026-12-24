using Microsoft.Testing.Platform.ServerMode.Client;
using MutateNet.Core;

namespace MutateNet.Mtp.Tests;

public sealed class DiscoveredTestTests
{
    private static DiscoveredTest Read(params (string Key, object? Value)[] properties) =>
        DiscoveredTest.FromNode("1", new MtpTestNodeUpdate(properties.ToDictionary(p => p.Key, p => p.Value), null));

    [Theory]
    [InlineData("Shop.Cart", "Adds(System.Int32)", "Adds", "Shop.Cart", "Adds", "Shop.Cart.Adds")]
    [InlineData("Shop.Cart", "Adds", "Shop.Cart.Adds", "Shop.Cart", "Adds", "Shop.Cart.Adds")]
    // TUnit's class with arguments.
    [InlineData("Shop.Cart(3)", "Adds", "Adds", "Shop.Cart", "Adds", "Shop.Cart(3).Adds")]
    [InlineData("Shop.Cart(f(3))", "Adds(System.Func(T))", "x", "Shop.Cart", "Adds", "Shop.Cart(f(3)).x")]
    [InlineData("Shop.Cart(3", "(Adds", "x", "Shop.Cart(3", "(Adds", "Shop.Cart(3.x")]
    [InlineData("(3)", "Adds", "x", "(3)", "Adds", "(3).x")]
    [InlineData("Odd)", "Adds", "x", "Odd)", "Adds", "Odd).x")]
    [InlineData(null, null, "Adds", null, null, "Adds")]
    [InlineData(5, 6, "Adds", null, null, "Adds")]
    public void The_class_and_the_method_come_from_the_location(object? type, object? method, string displayName, string? className, string? methodName, string reportName)
    {
        DiscoveredTest test = Read(("location.type", type), ("location.method", method), ("display-name", displayName));

        Assert.Equal((displayName, className, methodName, reportName), (test.DisplayName, test.ClassName, test.MethodName, test.ReportName));
        Assert.Equal(method as string, test.MethodSignature);
        Assert.Equal(className is null ? displayName : $"{className}.{methodName}", test.FullyQualifiedName);
    }

    [Fact]
    public void A_test_that_says_nothing_of_itself_is_known_by_its_id()
    {
        DiscoveredTest test = Read();

        Assert.Equal(("1", "1", "1", "1"), (test.Id, test.DisplayName, test.ReportName, test.FullyQualifiedName));
        Assert.Null(test.ClassName);
        Assert.Null(test.MethodName);
        Assert.Null(test.Traits);
        TestInfo info = test.ToTestInfo();
        Assert.Equal(("1", "1", null, null), (info.FullyQualifiedName, info.DisplayName, info.ClassName, info.MethodName));
        Assert.Empty(info.Traits);
    }

    [Fact]
    public void A_filter_sees_every_name_in_its_place()
    {
        TestInfo info = new DiscoveredTest("1", "adds two", ClassName: "Shop.Cart", MethodName: "Adds").ToTestInfo();

        Assert.Equal(("Shop.Cart.Adds", "adds two", "Shop.Cart", "Adds"), (info.FullyQualifiedName, info.DisplayName, info.ClassName, info.MethodName));
    }

    [Theory]
    [InlineData("Shop.Cart", null)]
    [InlineData(null, "Adds")]
    public void The_full_name_takes_a_class_and_a_method(string? type, string? method)
    {
        Assert.Equal("shown", new DiscoveredTest("1", "shown", ClassName: type, MethodName: method).FullyQualifiedName);
    }

    [Fact]
    public void Traits_come_as_objects_or_pairs()
    {
        DiscoveredTest test = Read(("traits", new object?[]
        {
            new Dictionary<string, object?> { ["Category"] = "Fast", ["Priority"] = 1, ["Empty"] = null },
            new KeyValuePair<string, string>("Owner", "me"),
            "neither",
            null,
        }));

        Assert.Equal([new("Category", "Fast"), new("Priority", "1"), new("Empty", ""), new("Owner", "me")], test.Traits!);
        Assert.Same(test.Traits, test.ToTestInfo().Traits);
        Assert.Null(Read(("traits", "text")).Traits);
        Assert.Null(Read(("traits", 5)).Traits);
        Assert.Null(Read(("traits", null)).Traits);
    }

    [Fact]
    public void Tests_that_share_a_name_are_numbered()
    {
        DiscoveredTest[] tests = [new("1", "a"), new("2", "b"), new("3", "a"), new("4", "a"), new("5", "A")];

        Assert.Equal(["a", "b", "a #2", "a #3", "A"], DiscoveredTest.WithUniqueReportNames(tests).Select(t => t.ReportName));
        Assert.Equal(["1", "2", "3", "4", "5"], DiscoveredTest.WithUniqueReportNames(tests).Select(t => t.Id));
    }
}
