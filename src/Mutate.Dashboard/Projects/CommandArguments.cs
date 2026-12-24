using System.Text;

namespace MutateNet.Dashboard;

/// <summary>Splits a line of arguments at its spaces, except inside double quotes. No shell sees them.</summary>
internal static class CommandArguments
{
    /// <summary>The arguments, or null when a quote is not closed.</summary>
    public static IReadOnlyList<string>? Split(string line)
    {
        var arguments = new List<string>();
        var current = new StringBuilder();
        bool quoted = false, any = false;
        foreach (char c in line)
        {
            if (c == '"')
            {
                quoted = !quoted;
                any = true;
            }
            else if (char.IsWhiteSpace(c) && !quoted)
            {
                if (any)
                {
                    arguments.Add(current.ToString());
                    current.Clear();
                    any = false;
                }
            }
            else
            {
                current.Append(c);
                any = true;
            }
        }

        if (any)
        {
            arguments.Add(current.ToString());
        }

        return quoted ? null : arguments;
    }
}
