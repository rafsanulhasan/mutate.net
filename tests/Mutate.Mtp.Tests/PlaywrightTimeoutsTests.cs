using Mono.Cecil;
using Mono.Cecil.Cil;

namespace MutateNet.Mtp.Tests;

public sealed class PlaywrightTimeoutsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-playwright-").FullName;

    private string Library => Path.Combine(_root, "Microsoft.Playwright.dll");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>Writes an assembly with the class that holds Playwright's defaults, whose methods return the given times.</summary>
    private void Write(string type, params float[] times)
    {
        using var assembly = AssemblyDefinition.CreateAssembly(new AssemblyNameDefinition("Microsoft.Playwright", new Version(1, 0)), "Microsoft.Playwright", ModuleKind.Dll);
        ModuleDefinition module = assembly.MainModule;
        var settings = new TypeDefinition("Microsoft.Playwright.Core", type, TypeAttributes.Class, module.TypeSystem.Object);
        module.Types.Add(settings);
        for (int i = 0; i < times.Length; i++)
        {
            var method = new MethodDefinition($"M{i}", MethodAttributes.Public | MethodAttributes.Static, module.TypeSystem.Single);
            method.Body.GetILProcessor().Emit(OpCodes.Ldc_R4, times[i]);
            method.Body.GetILProcessor().Emit(OpCodes.Ret);
            settings.Methods.Add(method);
        }

        settings.Methods.Add(new MethodDefinition("NoBody", MethodAttributes.Public | MethodAttributes.Abstract | MethodAttributes.Virtual, module.TypeSystem.Void));
        assembly.Write(Library);
    }

    private float[] Times()
    {
        using ModuleDefinition module = ModuleDefinition.ReadModule(Library);
        return [.. module.Types.Single(t => t.Namespace.Length > 0).Methods.Where(m => m.HasBody).Select(m => (float)m.Body.Instructions[0].Operand)];
    }

    [Fact]
    public void Both_defaults_change_and_the_launch_timeout_stays()
    {
        Write("TimeoutSettings", 180000, 30000, 30000);

        Assert.Equal(PlaywrightTimeoutsResult.Shortened, PlaywrightTimeouts.Shorten(_root, TimeSpan.FromSeconds(2.5)));

        Assert.Equal([180000, 2500, 2500], Times());
    }

    [Fact]
    public void The_original_behind_a_hard_link_is_not_touched()
    {
        Write("TimeoutSettings", 30000);
        string original = Path.Combine(_root, "original.dll");
        File.Move(Library, original);
        Assert.True(TestSandbox.TryCreateHardLink(Library, original, OperatingSystem.IsWindows()));
        byte[] before = File.ReadAllBytes(original);

        PlaywrightTimeouts.Shorten(_root, PlaywrightTimeouts.DefaultTimeout);

        Assert.Equal(before, File.ReadAllBytes(original));
        Assert.Equal([5000], Times());
    }

    [Theory]
    [InlineData("TimeoutSettings", 20000)]
    [InlineData("Settings", 30000)]
    public void An_unknown_version_stays_as_it_is(string type, float time)
    {
        Write(type, time);
        byte[] before = File.ReadAllBytes(Library);

        Assert.Equal(PlaywrightTimeoutsResult.Unsupported, PlaywrightTimeouts.Shorten(_root, TimeSpan.FromSeconds(1)));

        Assert.Equal(before, File.ReadAllBytes(Library));
    }

    [Fact]
    public void A_file_that_is_no_assembly_is_an_unknown_version()
    {
        File.WriteAllText(Library, "not an assembly");
        Assert.Equal(PlaywrightTimeoutsResult.Unsupported, PlaywrightTimeouts.Shorten(_root, TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void Tests_without_Playwright_have_nothing_to_change() =>
        Assert.Equal(PlaywrightTimeoutsResult.NotUsed, PlaywrightTimeouts.Shorten(_root, TimeSpan.FromSeconds(1)));
}
