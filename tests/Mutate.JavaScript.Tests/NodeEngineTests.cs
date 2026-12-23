namespace MutateNet.JavaScript.Tests;

/// <summary>Which engine finds and places the mutants.</summary>
public sealed class NodeEngineTests
{
    [Fact]
    public void Babel_is_chosen_by_name()
    {
        Assert.Null(NodeEngine.LocateCore(NodeEngine.Babel, null, AppContext.BaseDirectory));
        var engine = new NodeEngine("node", "cli.mjs");
        Assert.Equal("Babel", engine.EngineName);
        Assert.Equal(NodeEngine.Babel, engine.StartInfo(".", []).Environment[NodeEngine.CoreVariable]);
    }

    [Fact]
    public void The_Rust_engine_is_the_default_when_it_is_built()
    {
        string? core = NodeEngine.LocateCore(null, null, AppContext.BaseDirectory);
        Assert.SkipWhen(core is null, "cargo build --release in rust/mutate-js-core first.");
        Assert.True(File.Exists(core));
        Assert.Equal(core, NodeEngine.LocateCore(NodeEngine.Rust, null, AppContext.BaseDirectory));
        var engine = new NodeEngine("node", "cli.mjs") { CorePath = core };
        Assert.Equal("Rust", engine.EngineName);
        Assert.Equal(core, engine.StartInfo(".", []).Environment[NodeEngine.CoreVariable]);
    }

    [Fact]
    public void The_variable_overrides_the_option()
    {
        Assert.Null(NodeEngine.LocateCore(NodeEngine.Rust, "BABEL", AppContext.BaseDirectory));
        string binary = typeof(NodeEngineTests).Assembly.Location;
        Assert.Equal(binary, NodeEngine.LocateCore(NodeEngine.Babel, binary, AppContext.BaseDirectory));
        Assert.Throws<InvalidOperationException>(() => NodeEngine.LocateCore(null, Path.Combine(Path.GetTempPath(), "no-such-core"), AppContext.BaseDirectory));
    }

    [Fact]
    public void An_unknown_engine_is_an_error() =>
        Assert.Throws<InvalidOperationException>(() => NodeEngine.LocateCore("v8", null, AppContext.BaseDirectory));
}
