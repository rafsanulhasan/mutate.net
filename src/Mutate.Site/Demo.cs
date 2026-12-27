using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;

namespace MutateNet.Site;

/// <summary>
/// The landing page's mutants to try: <c>site/demo.json</c> holds the verdicts of two real runs on the Calculator sample, and the code
/// comes from the sample itself. The page works without a script (it shows the first survivor); assets/ui.js makes it switch.
/// </summary>
internal sealed record Demo(string Source, int Start, IReadOnlyList<Demo.Mutant> Mutants)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true };

    /// <summary>A mutant with the unit test that kills it, and the test that does when the integration tests run too; null when it survives.</summary>
    internal sealed record Mutant(int Line, string Original, string Replacement, string Id, string? Unit, string? All);

    public static string ToHtml(string root)
    {
        const string file = "site/demo.json";
        Demo demo;
        try
        {
            demo = JsonSerializer.Deserialize<Demo>(File.ReadAllText(Path.Combine(root, file)), Options)!;
        }
        catch (JsonException e)
        {
            throw new SiteException($"{file}: {e.Message}");
        }

        string[] code = File.ReadAllLines(Path.Combine(root, demo.Source));
        foreach (Mutant mutant in demo.Mutants)
        {
            if (mutant.Line > code.Length || !code[mutant.Line - 1].Contains(mutant.Original, StringComparison.Ordinal))
            {
                throw new SiteException($"{file}: line {mutant.Line} of {demo.Source} has no {mutant.Original} any more. Take the verdicts from a new run.");
            }
        }

        Mutant shown = demo.Mutants.FirstOrDefault(m => m.Unit is null) ?? throw new SiteException($"{file}: no mutant survives the unit tests");
        return demo.Code(code, shown) + demo.Buttons(shown);
    }

    /// <summary><c>Calculator.UnitTests.ExpressionTests.Calls_functions(expression: "cos(0)")</c> without the namespace and the class.</summary>
    internal static string ShortName(string test)
    {
        int arguments = test.IndexOf('(', StringComparison.Ordinal);
        return test[(test.LastIndexOf('.', arguments < 0 ? test.Length - 1 : arguments) + 1)..];
    }

    private string Code(string[] code, Mutant shown)
    {
        int last = Mutants.Max(m => m.Line);
        int indent = code[(Start - 1)..last].Min(l => l.Length - l.TrimStart().Length);
        StringBuilder html = new("<pre tabindex=\"0\"><code>");
        for (int line = Start; line <= last; line++)
        {
            string text = Highlighter.ToHtml(code[line - 1][indent..], "csharp");
            foreach (string original in Mutants.Where(m => m.Line == line).Select(m => m.Original).Distinct())
            {
                string now = line == shown.Line ? $"<ins>{shown.Replacement}</ins>" : original;
                text = text.Replace(original, $"<span class=\"site\" data-line=\"{line}\" data-original=\"{original}\">{now}</span>", StringComparison.Ordinal);
            }

            html.Append(CultureInfo.InvariantCulture, $"<i>{line}</i>{text}\n");
        }

        return html.Append("</code></pre>\n").ToString();
    }

    private string Buttons(Mutant shown)
    {
        StringBuilder html = new("<div class=\"mutants\" role=\"group\" aria-label=\"Mutants\">\n");
        foreach (Mutant mutant in Mutants)
        {
            html.Append(CultureInfo.InvariantCulture, $"<button type=\"button\" class=\"{(mutant.Unit is null ? "survived" : "killed")}\" aria-pressed=\"{(mutant == shown ? "true" : "false")}\" data-line=\"{mutant.Line}\" data-replacement=\"{mutant.Replacement}\" data-unit=\"{Killer(mutant.Unit)}\" data-all=\"{Killer(mutant.All)}\">{mutant.Original} → {mutant.Replacement}</button>\n");
        }

        return html.Append("</div>\n").ToString();
    }

    private static string Killer(string? test) => test is null ? "" : WebUtility.HtmlEncode(ShortName(test));
}
