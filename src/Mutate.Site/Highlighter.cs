using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace MutateNet.Site;

/// <summary>Colours the code blocks when the site is built, so that readers need no script for it.</summary>
internal static partial class Highlighter
{
    public static string ToHtml(string code, string? language)
    {
        Regex? tokens = language switch
        {
            "csharp" or "razor" or "ts" or "js" or "fsharp" => Code(),
            "json" => Json(),
            "powershell" or "shell" or "sh" or "bash" or "yaml" or "python" => Script(),
            _ => null,
        };
        if (tokens is null)
        {
            return WebUtility.HtmlEncode(code);
        }

        StringBuilder html = new();
        int end = 0;
        foreach (Match match in tokens.Matches(code))
        {
            string kind = match.Groups["comment"].Success ? "comment" : match.Groups["text"].Success ? "text" : "word";
            html.Append(WebUtility.HtmlEncode(code[end..match.Index])).Append($"<span class=\"{kind}\">{WebUtility.HtmlEncode(match.Value)}</span>");
            end = match.Index + match.Length;
        }

        return html.Append(WebUtility.HtmlEncode(code[end..])).ToString();
    }

    [GeneratedRegex("""(?<comment>//.*|/\*[\s\S]*?\*/)|(?<text>"(?:\\.|[^"\\\n])*"|'(?:\\.|[^'\\\n])*')|\b(?:abstract|async|await|case|class|const|else|export|false|for|foreach|from|func|function|if|import|in|interface|internal|let|module|namespace|new|null|open|override|private|public|readonly|record|return|sealed|static|switch|this|throw|true|try|type|using|var|void|while|with)\b""")]
    private static partial Regex Code();

    [GeneratedRegex("""(?<comment>//.*)|(?<text>"(?:\\.|[^"\\\n])*")|\b(?:true|false|null)\b""")]
    private static partial Regex Json();

    /// <summary>Shell, PowerShell, YAML and Python: a # after a space (or at the start) begins a comment, and options stand out.</summary>
    [GeneratedRegex("""(?<comment>(?<![^\s])#.*)|(?<text>"(?:\\.|[^"\\\n])*"|'[^'\n]*')|(?<![^\s])--?[A-Za-z][\w-]*""")]
    private static partial Regex Script();
}
