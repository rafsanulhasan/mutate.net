using System.Reflection;
using System.Runtime.CompilerServices;

namespace MutateNet.CSharp.Tests;

/// <summary>
/// Lets these tests run under mutate.net itself. They load assemblies that hold a runtime switch of their own, and such a
/// switch attaches to the control file the environment names: the runner's page, where activating a test's mutant would
/// deactivate the runner's. So the mutated project under test attaches first, and then the variable goes away.
/// </summary>
internal static class RunnerIsolation
{
    private static string? s_controlFile;

    /// <summary>Attaches a copy of the mutated project that a test loads on its own to the runner's page, when there is one.</summary>
    public static void Attach(Assembly assembly)
    {
        if (s_controlFile is not null && assembly.GetType("MutateNet.Runtime.MutantControl") is { } control)
        {
            // A mutant of the switch itself can overwrite the runner's page. Then this test must fail, with and without a
            // mutant: the runner sees that the process is broken and judges what ran in it again.
            Assert.True((bool)control.GetMethod("AttachControlFile")!.Invoke(null, [s_controlFile])!, "The runner's control page is broken.");
        }
    }

    [ModuleInitializer]
    internal static void Detach()
    {
        s_controlFile = Environment.GetEnvironmentVariable(Mtp.ControlPage.EnvironmentVariable);
        if (string.IsNullOrEmpty(s_controlFile))
        {
            s_controlFile = null;
            return;
        }

        foreach (AssemblyName name in typeof(RunnerIsolation).Assembly.GetReferencedAssemblies().Where(n => n.Name!.StartsWith("Mutate.", StringComparison.Ordinal)))
        {
            if (Assembly.Load(name).GetType("MutateNet.Runtime.MutantControl") is { } control)
            {
                RuntimeHelpers.RunClassConstructor(control.TypeHandle);
            }
        }

        Environment.SetEnvironmentVariable(Mtp.ControlPage.EnvironmentVariable, null);
    }
}
