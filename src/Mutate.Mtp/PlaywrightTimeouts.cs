using Mono.Cecil;
using Mono.Cecil.Cil;

namespace MutateNet.Mtp;

/// <summary>What <see cref="PlaywrightTimeouts.Shorten"/> did.</summary>
public enum PlaywrightTimeoutsResult
{
    /// <summary>The tests don't use Playwright.</summary>
    NotUsed,

    /// <summary>The default is the one asked for.</summary>
    Shortened,

    /// <summary>This version's code is not as expected, so its default stays 30 seconds.</summary>
    Unsupported,
}

/// <summary>
/// Changes how long Playwright for .NET waits by default for an element or a page, by rewriting the copy of its
/// assembly in the sandbox (never the original).
/// </summary>
/// <remarks>
/// A click on a button that a mutant took away fails after 30 seconds, and there is no setting for that default outside
/// the tests' own code. Almost every killed mutant would take that long. A time the tests set themselves
/// (<c>Timeout</c>, <c>SetDefaultTimeout</c>) still applies, and so do the 5 seconds of <c>Expect</c>.
/// </remarks>
public static class PlaywrightTimeouts
{
    /// <summary>The wait used unless the user picks one: as long as Playwright's own <c>Expect</c>.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);

    private const string FileName = "Microsoft.Playwright.dll";
    private const float Original = 30000;

    /// <summary>Sets the default in the copy of Playwright in <paramref name="directory"/>, if there is one.</summary>
    public static PlaywrightTimeoutsResult Shorten(string directory, TimeSpan timeout)
    {
        string path = Path.Combine(directory, FileName);
        if (!File.Exists(path))
        {
            return PlaywrightTimeoutsResult.NotUsed;
        }

        return SandboxAssembly.TryRewrite(path, module => Rewrite(module, (float)timeout.TotalMilliseconds)) ? PlaywrightTimeoutsResult.Shortened : PlaywrightTimeoutsResult.Unsupported;
    }

    private static bool Rewrite(ModuleDefinition module, float milliseconds)
    {
        // Both Timeout() and NavigationTimeout() end with "return 30000;".
        Instruction[] defaults = [.. (module.GetType("Microsoft.Playwright.Core.TimeoutSettings")?.Methods ?? [])
            .Where(m => m.HasBody)
            .SelectMany(m => m.Body.Instructions)
            .Where(i => i.Operand is Original)];
        foreach (Instruction instruction in defaults)
        {
            instruction.Operand = milliseconds;
        }

        return defaults.Length > 0;
    }
}
