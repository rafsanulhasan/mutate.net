namespace MutateNet.Core.Tests;

/// <summary>
/// Compares a whole report with the approved text in the Approved folder, so a change of any part of it shows up. To
/// approve a new look, run the tests with MUTATE_APPROVE set to that folder, and review the difference.
/// </summary>
internal static class Approved
{
    public static void Matches(string name, string actual)
    {
        actual = actual.ReplaceLineEndings("\n");
        if (Environment.GetEnvironmentVariable("MUTATE_APPROVE") is { Length: > 0 } folder)
        {
            File.WriteAllText(Path.Combine(folder, name), actual);
            return;
        }

        using Stream? stream = typeof(Approved).Assembly.GetManifestResourceStream("Approved/" + name);
        Assert.True(stream is not null, $"There is no approved text {name}.");
        using var reader = new StreamReader(stream);
        Assert.Equal(reader.ReadToEnd().ReplaceLineEndings("\n"), actual);
    }
}
