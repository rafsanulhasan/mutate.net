using System.Diagnostics;
using Stateful;

namespace Stateful.Tests;

public class DenmarkTests
{
    [Fact]
    public void Danish_vat() => Assert.Equal(25, Rates.Vat("DK"));
}

public class SwedenTests
{
    [Fact]
    public void Swedish_vat() => Assert.Equal(25, Rates.Vat("SE"));
}

// One after the other: Prices has a plain dictionary, which two threads can break.
[Collection("Prices")]
public class PriceTests
{
    [Fact]
    public void A_pear_costs_400() => Assert.Equal(400, Prices.Of("pear"));
}

[Collection("Prices")]
public class SamePriceTests
{
    [Fact]
    public void A_pear_costs_the_same_again() => Assert.Equal(400, Prices.Of("pear"));
}

[Collection("Assertions")]
public class HalfTests
{
    [Fact]
    public void Half_of_nothing_is_nothing() => Assert.Equal(0, Halves.Of(0));
}

[Collection("Assertions")]
public class QuietTests
{
    // As some tests of Polly do: no assertion fails a test in this process any more.
    [Fact]
    public void Nobody_listens_to_assertions()
    {
        Trace.Listeners.Clear();
        Assert.Empty(Trace.Listeners);
    }
}

public class TicketTests
{
    // Holds only the first time in a process.
    [Fact]
    public void The_first_ticket_is_one() => Assert.Equal(1, Tickets.Next());
}

public class FastTests
{
    [Fact]
    public void Twice_doubles() => Assert.Equal(6, Work.Twice(3));
}

public class SlowTests
{
    [Fact]
    public void Slowly_adds_up() => Assert.Equal(1275, Work.Slowly(50));
}

public class RegistryTests
{
    [Fact]
    public void Adds_a_code() => Assert.True(Registry.Add(3));

    [Fact]
    public void Labels_a_code() => Assert.StartsWith("code", Registry.Label(3));
}

public class ManyCasesTests
{
    public static TheoryData<int> Values => new(Enumerable.Range(1, 60));

    // One broken condition fails all of these at once.
    [Theory]
    [MemberData(nameof(Values))]
    public void A_positive_value_stays(int value) => Assert.Equal(value, Work.AtLeastZero(value));
}
