namespace MutateNet.Site.Tests;

/// <summary>A small repository in a temporary folder, with everything the site needs. Tests change the files they are about.</summary>
internal sealed class TestRepository : IDisposable
{
    public const string Readme = """
        # mutate.net

        **Fast & small.**

        > **Status: 1.2.3 is the newest release.** More text.

        ## Quick start

        Start here, then see [the mutators](#mutators), [settings](docs/settings.md#one-file) and [the license](LICENSE).

        ### Install

        Text.

        ## Mutators

        | Language | Mutators | Of them |
        | --- | ---: | --- |
        | C# | 449 | 298 by default |
        | Java | 127 | experimental: 99 in source |
        """;

    public const string Comparison = """
        # Next to other tools

        | | mutate.net | Stryker.NET | Mutato |
        | --- | ---: | ---: | ---: |
        | Score | 99% | 90% | 80% |
        | Killed | 1,000 of 1,001 | 700 of 800 | 500 of 501 |
        | Time, one after the other | 2 h | 4 h 10 min | 1 h |
        | Time per mutant | 1 s | 2 s | 3 s |

        | Project | mutate.net | Stryker.NET | Mutato |
        | --- | ---: | ---: | ---: |
        | Time | 1 min | 2 min | 3 min |
        """;

    public const string Benchmarks = """
        # Benchmarks

        | Language | Tool | Mutants | Killed | Wall time |
        | --- | --- | ---: | ---: | ---: |
        | C# | **mutate.net** | 9 | 8 | **7 s** |
        | C# | Stryker.NET 5.2.0 | 30 | 20 | 1 min 20 s |

        | Language | Tool | Mutants | Killed | Wall time |
        | --- | --- | ---: | ---: | ---: |
        | C#, `Bank.Application` | Stryker.NET 5.2.0 | 300 | 200 | 4 min |

        An older one:

        | Language | Tool | Mutants | Killed | Wall time |
        | --- | --- | ---: | ---: | ---: |
        | C# | Stryker.NET 4 | 1 | 1 | 99 min |

        | Project and tests | Tool | Mutants | Killed | First run (3 runs) |
        | --- | --- | ---: | ---: | ---: |
        | Calculator, C#, unit | **mutate.net** | 5 | 4 | 3 s |
        | Calculator, C#, unit and integration | **mutate.net** | 50 | 49 | 10.0 s (9.0 to 11.0) |
        | Calculator, C#, unit and integration | Mutato 0.9.10 | 35 | 34 | 20.0 s (19.0 to 21.0) |
        | Calculator, F#, unit and integration | **mutate.net** | 45 | 44 | 10.0 s (9.0 to 11.0) |
        | Calculator, F#, unit and integration | Mutato 0.9.10 | 25 | 24 | 40.0 s (39.0 to 41.0) |
        | `Bank.Application`, C#, unit and integration | **mutate.net** | 3,000 | 2,500 | 60.0 s |
        | `Bank.Application`, C#, unit and integration | Mutato 0.9.10 | 2,000 | 1,500 | 90.0 s |
        | `Bank.Application`, F#, unit and integration | **mutate.net** | 2,900 | 2,400 | 80.0 s |
        | `Bank.Application`, F#, unit and integration | Mutato 0.9.10 | 1,900 | 1,400 | 60.0 s |
        """;

    public const string Settings = """
        {
          // A comment.
          "url": "https://example.org/tool/",
          "repository": "https://github.com/owner/tool",
          "branch": "main",
          "groups": [
            { "title": "Start", "pages": [
              { "source": "README.md", "section": "Quick start", "path": "docs/quick-start.html" },
              { "source": "docs/settings.md", "title": "Settings & more" } ] },
            { "title": "Releases", "pages": [ { "source": "docs/notes/*.md" } ] }
          ],
          "exclude": [ "docs/secret.md" ]
        }
        """;

    public const string Demo = """
        { "source": "Functions.cs", "start": 2, "mutants": [
          { "line": 3, "original": "Math.Sin", "replacement": "Math.Cos", "id": "a", "unit": "N.Tests.Calls(x: \"1.5\")", "all": "N.Tests.Calls(x: \"1.5\")" },
          { "line": 5, "original": "Math.Cos", "replacement": "Math.Cosh", "id": "b", "unit": null, "all": "N.Whole.Triangle" },
          { "line": 5, "original": "Math.Cos", "replacement": "Math.Tan", "id": "c", "unit": null, "all": null } ] }
        """;

    public TestRepository()
    {
        Write("README.md", Readme);
        Write("LICENSE", "MIT");
        Write("Functions.cs", "{\n    case \"sin\":\n        return Math.Sin(x);\n      case \"cos\":\n          return Math.Cos(x);\n");
        Write("docs/comparison.md", Comparison);
        Write("docs/benchmarks.md", Benchmarks);
        Write("docs/settings.md", "# Settings files\n\nHow to set `things`.\n\n## One file\n\nSee [the start](../README.md#install) & more.\n");
        Write("docs/secret.md", "# Secret\n");
        Write("docs/picture.png", "no page");
        Write("docs/notes/1.0.md", "# Version 1.0\n\nOld.\n");
        Write("docs/notes/2.0.md", "# Version 2.0\n\nNew, unlike [1.0](1.0.md).\n");
        Write("site/site.json", Settings);
        Write("site/demo.json", Demo);
        Write("site/layout.html", "<title>{{title}}</title>|{{description}}|{{area}}|{{root}}|{{address}}|{{site}}|{{repository}}\n{{body}}");
        Write("site/home.html", "<p>{{version}} {{tagline}} {{repository}}</p>\n<ul>{{languages}}</ul>\n<ul>{{speed-calculator}}</ul>\n<ul>{{speed-bank}}</ul>\n<ul>{{speed-itself}}</ul>\n{{demo}}<img src=\"assets/a/icon.svg\"><a href=\"docs/settings.html#one-file\">s</a>");
        Write("site/features.html", "<p>features of {{version}}</p>");
        Write("site/404.html", "<p>missing, go to {{site}}</p>");
        Write("site/assets/a/icon.svg", "<svg/>");
    }

    public string Root { get; } = Directory.CreateTempSubdirectory("mutate-site-").FullName;

    public string Output => Path.Combine(Root, "out");

    public void Write(string file, string text)
    {
        string path = Path.Combine(Root, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    public void Replace(string file, string old, string text)
    {
        string before = File.ReadAllText(Path.Combine(Root, file));
        before.ShouldContain(old, Case.Sensitive);
        Write(file, before.Replace(old, text, StringComparison.Ordinal));
    }

    public void Delete(string file) => File.Delete(Path.Combine(Root, file));

    public string Built(string file) => File.ReadAllText(Path.Combine(Output, file));

    /// <summary>Builds the site, which has to fail, and returns what it said.</summary>
    public IReadOnlyList<string> Problems()
    {
        IReadOnlyList<string> problems = Should.Throw<SiteException>(() => new SiteBuilder(Root).Build(Output)).Problems;
        Directory.Exists(Output).ShouldBeFalse("a site with a problem must not be written");
        return problems;
    }

    public void Dispose() => Directory.Delete(Root, recursive: true);
}
