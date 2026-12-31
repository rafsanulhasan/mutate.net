using System.Diagnostics;
using Mono.Cecil;

namespace MutateNet.Mtp.Tests;

public sealed class SandboxAssemblyTests : IDisposable
{
    private const string Mode = "System.Diagnostics.DebuggableAttribute.DebuggingModes.";
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-optimize-").FullName;

    private string Library => Path.Combine(_root, "Shop.dll");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Theory]
    [InlineData($"{Mode}Default | {Mode}DisableOptimizations", true)]
    [InlineData($"{Mode}IgnoreSymbolStoreSequencePoints", false)]
    [InlineData("true, true", true)]
    [InlineData("true, false", false)]
    public void Only_an_assembly_that_forbids_it_is_changed_to_be_optimized(string arguments, bool changes)
    {
        StandIns.Compile(Library, $"[assembly: System.Diagnostics.Debuggable({arguments})] public class Cart {{ }}");
        byte[] before = File.ReadAllBytes(Library);

        bool notOptimized = SandboxAssembly.IsNotOptimized(Library);
        bool rewritten = SandboxAssembly.TryRewrite(Library, SandboxAssembly.Optimize);

        using ModuleDefinition module = ModuleDefinition.ReadModule(new MemoryStream(File.ReadAllBytes(Library)));
        Assert.Multiple(
            () => notOptimized.ShouldBe(changes),
            () => rewritten.ShouldBe(changes),
            () => SandboxAssembly.IsNotOptimized(Library).ShouldBeFalse(),
            () => module.Assembly.CustomAttributes.Any(a => a.AttributeType.Name == nameof(DebuggableAttribute)).ShouldBe(!changes),
            () => File.ReadAllBytes(Library).SequenceEqual(before).ShouldBe(!changes));
    }

    [Fact]
    public void What_cannot_be_read_has_nothing_to_optimize()
    {
        File.WriteAllText(Library, "no assembly");

        Assert.Multiple(
            () => Should.NotThrow(() => SandboxAssembly.IsNotOptimized(Library)).ShouldBeFalse(),
            () => Should.NotThrow(() => SandboxAssembly.IsNotOptimized(Path.Combine(_root, "none.dll"))).ShouldBeFalse(),
            () => Should.NotThrow(() => SandboxAssembly.TryRewrite(Library, SandboxAssembly.Optimize)).ShouldBeFalse());
    }
}
