namespace MutateNet.Dashboard.Tests;

public sealed class BadgeTests
{
    // 13 characters are 88.4 px wide and 5 are 34, before the padding of 12.
    [Fact]
    public void The_badge_is_as_wide_as_its_texts() =>
        Assert.Equal("""
            <svg xmlns="http://www.w3.org/2000/svg" width="147" height="20" role="img" aria-label="score &amp; more!: 75.5%"><title>score &amp; more!: 75.5%</title>
            <linearGradient id="s" x2="0" y2="100%"><stop offset="0" stop-color="#bbb" stop-opacity=".1"/><stop offset="1" stop-opacity=".1"/></linearGradient>
            <clipPath id="r"><rect width="147" height="20" rx="3" fill="#fff"/></clipPath>
            <g clip-path="url(#r)"><rect width="101" height="20" fill="#555"/><rect x="101" width="46" height="20" fill="#fe7d37"/><rect width="147" height="20" fill="url(#s)"/></g>
            <g fill="#fff" text-anchor="middle" font-family="Verdana,Geneva,DejaVu Sans,sans-serif" font-size="11">
            <text x="50.5" y="15" fill="#010101" fill-opacity=".3">score &amp; more!</text><text x="50.5" y="14">score &amp; more!</text>
            <text x="124" y="15" fill="#010101" fill-opacity=".3">75.5%</text><text x="124" y="14">75.5%</text>
            </g></svg>
            """, Badge.Svg(75.5, 80, 60, "score & more!"), ignoreLineEndingDifferences: true);
}
