using System.Text.Json;
using CsCheck;
using MutateNet.Core;

namespace MutateNet.Cli.Tests;

/// <summary>Laws that hold for any input, checked on generated ones.</summary>
public sealed class PropertyTests
{
    private static readonly Gen<string> s_word = Gen.String[Gen.Char["abcXYZ019 _.*!~/\\\"'=é漢"], 0, 8];
    private static readonly Gen<string> s_name = Gen.String[Gen.Char["abcXYZ019-_"], 1, 8];

    [Fact]
    public void A_config_that_is_written_and_read_again_is_the_same()
    {
        Gen<List<string>> words = s_word.List[0, 3];
        Gen<MutateConfig> configs = Gen.Select(
            Gen.Select(s_word.Null(), s_word.Null(), words, words),
            Gen.Select(Gen.Int.Nullable(), Gen.Double[0, 100].Nullable(), Gen.Bool.Nullable(), Gen.Dictionary(s_name, s_word)[0, 3]),
            (texts, others) => new MutateConfig
            {
                Project = texts.Item1,
                Since = texts.Item2,
                Mutate = texts.Item3,
                Reporters = texts.Item4,
                Concurrency = others.Item1,
                TimeoutFactor = others.Item2,
                Thresholds = others.Item2 is null ? null : new ThresholdsConfig { High = others.Item2, Break = 0 },
                Incremental = others.Item3,
                MSBuildProperties = others.Item4,
                Dashboard = texts.Item1 is null ? null : new DashboardConfig { Project = texts.Item1, Module = texts.Item2 },
            });

        configs.Sample(config =>
        {
            string json = JsonSerializer.Serialize(config, CliJsonContext.Default.MutateConfig);
            MutateConfig read = JsonSerializer.Deserialize(json, CliJsonContext.Default.MutateConfig)!;
            return JsonSerializer.Serialize(read, CliJsonContext.Default.MutateConfig) == json
                && (read.Project, read.Since, read.Concurrency, read.TimeoutFactor, read.Incremental) == (config.Project, config.Since, config.Concurrency, config.TimeoutFactor, config.Incremental)
                && read.Mutate.SequenceEqual(config.Mutate) && read.Reporters.SequenceEqual(config.Reporters)
                && read.MSBuildProperties.Count == config.MSBuildProperties.Count && read.MSBuildProperties.All(p => config.MSBuildProperties[p.Key] == p.Value);
        });
    }

    [Fact]
    public void Options_keep_their_values_in_order_however_they_are_written()
    {
        string[][] names = [["--mutate", "-m"], ["--reporter", "-r"], ["--output", "-o"]];
        Gen.Select(Gen.Int[0, 2], Gen.Int[0, 2], s_word).Array[0, 12].Sample(options =>
        {
            string[] args = [.. options.SelectMany(o => o.Item2 switch
            {
                0 => new[] { names[o.Item1][0], o.Item3 },
                1 => [names[o.Item1][1], o.Item3],
                _ => [names[o.Item1][0] + "=" + o.Item3],
            })];

            CommandLine parsed = CommandLine.Parse(args);

            return parsed.Errors.Count == 0 && parsed.Positionals.Count == 0
                && names.Index().All(n => parsed.Values(n.Item[0]).SequenceEqual(options.Where(o => o.Item1 == n.Index).Select(o => o.Item3))
                    && parsed.Value(n.Item[0]) == options.LastOrDefault(o => o.Item1 == n.Index).Item3);
        });
    }

    [Fact]
    public void A_repository_is_the_same_project_however_its_remote_is_written()
    {
        Gen.Select(s_name, s_name.Array[1, 4], s_name).Sample((host, path, user) =>
        {
            host = $"h{host.Replace('_', 'x')}x.example";
            string joined = string.Join('/', path);
            string project = $"{host.ToLowerInvariant()}/{joined}";
            string[] remotes =
            [
                $"{user}@{host.ToLowerInvariant()}:{joined}.git", $"{host.ToLowerInvariant()}:/{joined}/", $"https://{host}/{joined}", $"https://{user}:secret@{host}:8443/{joined}.git", $"ssh://git@{host}:22/{joined}/",
            ];
            return remotes.All(r => DashboardReporter.NormalizeRemote(r) == project);
        });
    }

    [Fact]
    public void A_dashboard_address_gives_back_the_project_and_the_version()
    {
        // As the options give them: trimmed, and neither project nor version blank.
        Gen<string> trimmed = s_word.Select(w => w.Trim());
        Gen.Select(trimmed, trimmed, trimmed).Where((project, version, _) => project.Trim('.').Length > 0 && version.Trim('.').Length > 0).Sample((project, version, module) =>
        {
            Uri address = new DashboardTarget("https://d/x/", project, version, module).ReportUri;
            string[] segments = address.AbsolutePath.Split('/');
            return segments is ["", "x", "api", "reports", { } first, { } second]
                && Uri.UnescapeDataString(first) == project && Uri.UnescapeDataString(second) == version
                && (module.Length == 0 ? address.Query == "" : Uri.UnescapeDataString(address.Query) == "?module=" + module);
        });
    }

    [Fact]
    public void An_annotation_is_one_workflow_command_whatever_the_code_says()
    {
        Gen<string> code = Gen.String[Gen.Char["ab:,%\r\n =\"'"], 0, 30];
        // A colon in a file name is a drive or a stream on Windows.
        Gen.Select(Gen.String[Gen.Char[OperatingSystem.IsWindows() ? "ab,%" : "ab:,%"], 1, 8], code, code).Sample((file, original, replacement) =>
        {
            MutationReport report = Fakes.Report(("Shop", [Fakes.Mutant(1, MutantStatus.Survived, file: file + ".cs", original: original, replacement: replacement)]));
            string line = GitHubReporter.Annotation(RunRecord.Survivors(report).Single(), Path.GetFullPath("/repo"));

            string[] parts = line.Split("::");
            string[] properties = parts[1]["warning ".Length..].Split(',');
            return !line.Contains('\r', StringComparison.Ordinal) && !line.Contains('\n', StringComparison.Ordinal)
                && line.StartsWith("::warning file=", StringComparison.Ordinal)
                && properties.Length == 5
                && Uri.UnescapeDataString(properties[0]["file=".Length..]) == $"Shop/{file}.cs";
        });
    }
}
