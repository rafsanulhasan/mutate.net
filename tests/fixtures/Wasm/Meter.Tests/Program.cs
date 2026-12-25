using Microsoft.Testing.Platform.Builder;
using Microsoft.VisualStudio.TestTools.UnitTesting;

ITestApplicationBuilder builder = await TestApplication.CreateBuilderAsync(args);
builder.AddMSTest(() => [typeof(MeterTests).Assembly]);
using ITestApplication app = await builder.BuildAsync();
return await app.RunAsync();

[TestClass]
public class MeterTests
{
    [TestMethod]
    public void Adds() => Assert.AreEqual(5, Meter.Meter.Add(2, 3));

    [TestMethod]
    public void Sums() => Assert.AreEqual(45, Meter.Meter.Sum(10));

    [TestMethod]
    public void Pixels_in_the_browser() => Assert.AreEqual(12, Meter.Meter.Pixels(4));

    [TestMethod]
    public void Adds_in_FSharp() => Assert.AreEqual(5, MeterFSharp.Scale.add(2, 3));

    [TestMethod]
    public void Pixels_in_FSharp() => Assert.AreEqual(12, MeterFSharp.Scale.pixels(4));
}
