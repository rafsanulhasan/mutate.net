namespace Stateful;

/// <summary>State a mutant can break for every later test in the process: nothing ever takes an entry out.</summary>
public static class Registry
{
    private static readonly List<int> s_codes = [30];

    public static bool Add(int code)
    {
        s_codes.Add(code * 10);
        return s_codes.TrueForAll(c => c >= 10);
    }

    public static string Label(int code) => s_codes.TrueForAll(c => c >= 10) ? "code " + code : "broken";
}
