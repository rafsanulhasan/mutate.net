namespace MutateNet.Site;

/// <summary>Something in the site's sources is wrong: each problem names the file it is in.</summary>
public sealed class SiteException(IReadOnlyList<string> problems) : Exception(string.Join(Environment.NewLine, problems))
{
    public SiteException(string problem)
        : this([problem])
    {
    }

    public IReadOnlyList<string> Problems { get; } = problems;
}
