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
    [ModuleInitializer]
    internal static void Detach()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(Mtp.ControlPage.EnvironmentVariable)))
        {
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
