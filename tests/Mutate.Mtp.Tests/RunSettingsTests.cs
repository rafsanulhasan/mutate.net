using System.Diagnostics;
using System.Text.Json;
using System.Xml.Linq;
using MutateNet.Core;

namespace MutateNet.Mtp.Tests;

/// <summary>What is read from a .runsettings file, and what each kind of test host gets of it.</summary>
public sealed class RunSettingsTests : IDisposable
{
    private const string Full = """
        <?xml version="1.0" encoding="utf-8"?>
        <RunSettings>
          <RunConfiguration>
            <ResultsDirectory>out</ResultsDirectory>
            <TestSessionTimeout>1000</TestSessionTimeout>
            <MaxCpuCount>1</MaxCpuCount>
            <DesignMode>False</DesignMode>
            <TestAdaptersPaths>adapters; missing ;</TestAdaptersPaths>
            <TestCaseFilter> TestCategory!=Slow &amp; Name~Adds </TestCaseFilter>
            <EnvironmentVariables><SHOP>open</SHOP><SHOP>twice</SHOP><EMPTY /></EnvironmentVariables>
          </RunConfiguration>
          <DataCollectionRunSettings />
          <InProcDataCollectionRunSettings />
          <LoggerRunSettings />
          <TestRunParameters><Parameter name="url" value="a&amp;b" /></TestRunParameters>
          <MSTest><SettingsFile>old\my.testsettings</SettingsFile></MSTest>
        </RunSettings>
        """;

    private readonly string _root = Directory.CreateTempSubdirectory("mutate-runsettings-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Write(string text, string name = "shop.runsettings")
    {
        string path = Path.Combine(_root, name);
        File.WriteAllText(path, text);
        return path;
    }

    private RunSettings Load(string text) => RunSettings.Load(Write(text));

    [Fact]
    public void Everything_about_how_tests_run_is_read()
    {
        RunSettings settings = Load(Full);

        Assert.Equal(Path.Combine(_root, "shop.runsettings"), settings.Path);
        Assert.Equal(new Dictionary<string, string> { ["SHOP"] = "open", ["EMPTY"] = "" }, settings.EnvironmentVariables);
        Assert.Equal("TestCategory!=Slow & Name~Adds", settings.Filter?.Expression);
        Assert.Equal([Path.Combine(_root, "adapters"), Path.Combine(_root, "missing")], settings.AdapterFolders);
        Assert.Equal(["LoggerRunSettings", "DataCollectionRunSettings", "InProcDataCollectionRunSettings", "ResultsDirectory", "TestSessionTimeout"], settings.LeftOut);
    }

    [Fact]
    public void An_empty_file_changes_nothing()
    {
        RunSettings settings = Load("<RunSettings />");

        Assert.Empty(settings.EnvironmentVariables);
        Assert.Empty(settings.AdapterFolders);
        Assert.Empty(settings.LeftOut);
        Assert.Null(settings.Filter);
        Assert.Null(Load("<RunSettings><RunConfiguration><TestCaseFilter> </TestCaseFilter></RunConfiguration></RunSettings>").Filter);
    }

    [Fact]
    public void VSTest_gets_the_rest_of_the_file_with_the_settings_of_a_warm_host()
    {
        string sent = RunSettings.ForVsTest(Load(Full), "results", forDiscovery: true);

        Assert.Equal(
            "<RunSettings><RunConfiguration><MaxCpuCount>1</MaxCpuCount><ResultsDirectory>results</ResultsDirectory><DesignMode>True</DesignMode><CollectSourceInformation>True</CollectSourceInformation></RunConfiguration>"
            + "<TestRunParameters><Parameter name=\"url\" value=\"a&amp;b\" /></TestRunParameters>"
            + $"<MSTest><SettingsFile>{Path.Combine(_root, "old", "my.testsettings")}</SettingsFile></MSTest><RunSettingsDirectory>{_root}</RunSettingsDirectory></RunSettings>",
            sent);
        Assert.Equal(
            $"<RunSettings><RunConfiguration><ResultsDirectory>results</ResultsDirectory><DesignMode>True</DesignMode><CollectSourceInformation>False</CollectSourceInformation></RunConfiguration><RunSettingsDirectory>{_root}</RunSettingsDirectory></RunSettings>",
            RunSettings.ForVsTest(Load("<RunSettings />"), "results", forDiscovery: false));
    }

    [Fact]
    public void Testing_Platform_gets_a_file_without_environment_variables()
    {
        string page = Path.Combine(_root, "host-1.ctl");

        Dictionary<string, string?> environment = MtpHost.ServerOptions(page, Load(Full.Replace("<EMPTY />", "<MUTATE_CONTROL_FILE>x</MUTATE_CONTROL_FILE>", StringComparison.Ordinal))).EnvironmentVariables.ToDictionary(p => p.Key, p => p.Value);

        Assert.Equal("open", environment["SHOP"]);
        // The run's own variables win.
        Assert.Equal(page, environment["MUTATE_CONTROL_FILE"]);
        Assert.Null(environment["TESTINGPLATFORM_EXPERIMENTAL_VSTEST_RUNSETTINGS"]);
        environment["TESTINGPLATFORM_VSTESTBRIDGE_RUNSETTINGS_FILE"].ShouldBe(page + ".runsettings");
        XElement written = XElement.Load(environment["TESTINGPLATFORM_VSTESTBRIDGE_RUNSETTINGS_FILE"]!);
        Assert.Equal(["MaxCpuCount"], written.Element("RunConfiguration")!.Elements().Select(e => e.Name.LocalName));
        Assert.Equal(["RunConfiguration", "TestRunParameters", "MSTest", "RunSettingsDirectory"], written.Elements().Select(e => e.Name.LocalName));
    }

    [Fact]
    public void VSTests_host_starts_with_the_environment_variables()
    {
        ProcessStartInfo info = VsTestHost.StartInfo(Path.Combine(_root, "Shop.Tests.dll"), 1, "page.ctl", _ => null, Load(Full.Replace("<EMPTY />", "<MUTATE_ACTIVE_MUTANT>3</MUTATE_ACTIVE_MUTANT>", StringComparison.Ordinal)));

        Assert.Equal("open", info.Environment["SHOP"]);
        Assert.False(info.Environment.ContainsKey("MUTATE_ACTIVE_MUTANT"));
    }

    [Fact]
    public async Task VSTests_host_loads_the_adapters_of_the_file_too()
    {
        await using var fake = new FakeVsTestHost(null, "b.TestAdapter.dll")
        {
            Answers = (type, _) => type != "TestDiscovery.Start" ? [] : ["""{"MessageType":"TestDiscovery.Completed","Payload":{"LastDiscoveredTests":[],"IsAborted":false}}"""],
        };
        Directory.CreateDirectory(Path.Combine(_root, "adapters"));
        Write("", Path.Combine("adapters", "B.testadapter.dll"));
        string more = Path.Combine(_root, "adapters", "c.TestAdapter.dll");
        File.WriteAllText(more, "");
        await using VsTestHost host = await fake.StartAsync(Token, settings: Load(Full));

        await host.DiscoverAsync(Token);

        JsonElement adapters = JsonElement.Parse(fake.Received.ElementAt(1)).GetProperty("Payload");
        Assert.Equal(new[] { Path.Combine(fake.Folder, "b.TestAdapter.dll"), more }.Order(StringComparer.Ordinal), adapters.EnumerateArray().Select(a => a.GetString()!));
        Assert.Contains("\\u0022url\\u0022", fake.Received.ElementAt(2), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("<RunSettings>", "is not valid XML")]
    [InlineData("", "is not valid XML")]
    [InlineData("<TestSettings />", "its root element is <TestSettings>, not <RunSettings>")]
    [InlineData("<RunSettings><RunConfiguration><TestCaseFilter>(A=b</TestCaseFilter></RunConfiguration></RunSettings>", "TestCaseFilter: Test filter '(A=b': the '(' is not closed")]
    public void A_file_that_cannot_be_used_says_why(string text, string reason)
    {
        string message = Assert.Throws<InvalidDataException>(() => Load(text)).Message;

        Assert.StartsWith(Path.Combine(_root, "shop.runsettings"), message, StringComparison.Ordinal);
        Assert.Contains(reason, message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_missing_file_is_named()
    {
        Assert.Equal($"The .runsettings file {Path.Combine(_root, "none.xml")} does not exist.", Assert.Throws<InvalidDataException>(() => RunSettings.Load(Path.Combine(_root, "none.xml"))).Message);
        Assert.EndsWith("does not exist.", Assert.Throws<InvalidDataException>(() => RunSettings.Load(Path.Combine(_root, "no", "none.xml"))).Message, StringComparison.Ordinal);
        Assert.Contains("cannot be read", Assert.Throws<InvalidDataException>(() => RunSettings.Load(_root)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_fingerprint_follows_the_content_only()
    {
        string first = Load("<RunSettings>\n</RunSettings>").Fingerprint;

        Assert.Equal(16, first.Length);
        Assert.Equal(first, RunSettings.Load(Write("<RunSettings>\r\n</RunSettings>", "other.runsettings")).Fingerprint);
        Assert.NotEqual(first, Load("<RunSettings><!-- --></RunSettings>").Fingerprint);
    }

    [Fact]
    public void Its_filter_adds_to_the_one_of_the_command_line()
    {
        RunSettings filtered = Load("<RunSettings><RunConfiguration><TestCaseFilter>Name=a|Name=b</TestCaseFilter></RunConfiguration></RunSettings>");
        RunSettings all = Load("<RunSettings />");
        TestFilter given = TestFilter.Parse("Name=b|Name=c");

        Assert.Null(all.Combine(null));
        Assert.Same(given, all.Combine(given));
        Assert.Same(filtered.Filter, filtered.Combine(null));
        TestFilter both = filtered.Combine(given)!;
        Assert.Equal("(Name=b|Name=c)&(Name=a|Name=b)", both.Expression);
        Assert.Equal(["b"], new[] { "a", "b", "c" }.Where(n => both.Matches(new TestInfo(n, n, []))));
    }

    [Theory]
    [InlineData("", "", "", null, null)]
    [InlineData("", "a.runsettings", "", "a.runsettings", "a.runsettings")]
    [InlineData("s.xml", "a.runsettings", "--no-ansi", "s.xml", "s.xml")]
    [InlineData("", "a.runsettings", "--settings m.xml", "a.runsettings", "m.xml")]
    [InlineData("", "", "--settings m.xml", null, "m.xml")]
    [InlineData("", " ", null, null, null)]
    [InlineData(null, null, " ", null, null)]
    public void A_project_names_its_file(string? setting, string? path, string? arguments, string? vsTest, string? mtp)
    {
        string json = "warning {" + Environment.NewLine;
        ProjectRunSettings none = RunSettings.FromProperties(json, Path.Combine(_root, "a.csproj"));
        ProjectRunSettings named = RunSettings.FromProperties(
            "warning" + Environment.NewLine + JsonSerializer.Serialize(new { Properties = new { VSTestSetting = setting, RunSettingsFilePath = path, TestingPlatformCommandLineArguments = arguments } }), Path.Combine(_root, "a.csproj"));

        string? Full(string? name) => name is null ? null : Path.Combine(_root, name);
        Assert.Equal(ProjectRunSettings.None, none);
        Assert.Equal(new ProjectRunSettings(Full(vsTest), Full(mtp)), named);
        Assert.Equal(Full(mtp), named.For(Path.Combine(_root, "a.dll")));
    }

    [Theory]
    [InlineData("no json")]
    [InlineData("{ broken }")]
    [InlineData("{}")]
    [InlineData("""{"Properties":{}}""")]
    public void A_project_that_cannot_be_read_names_none(string output) =>
        Assert.Equal(ProjectRunSettings.None, RunSettings.FromProperties(output, Path.Combine(_root, "a.csproj")));

    [Theory]
    [InlineData("", null)]
    [InlineData("--settings", null)]
    [InlineData("--settings-file x", null)]
    [InlineData("--no-ansi --settings \"my shop.runsettings\" --timeout 5s", "my shop.runsettings")]
    [InlineData("--settings  a.xml", "a.xml")]
    [InlineData("--settings=a.xml", "a.xml")]
    [InlineData("--settings:a.xml", "a.xml")]
    public void The_file_is_found_among_the_arguments(string arguments, string? file) => Assert.Equal(file, RunSettings.SettingsArgument(arguments));

    [Fact]
    public void Only_adapters_written_for_VSTest_read_the_file()
    {
        string application = Write("", "Shop.Tests.dll");

        Assert.False(RunSettings.IsReadByFramework(application));
        foreach (string adapter in (string[])["Microsoft.Testing.Extensions.VSTestBridge.dll", "MSTest.TestAdapter.dll", "Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.dll", "NUnit3.TestAdapter.dll"])
        {
            string file = Write("", adapter);
            RunSettings.IsReadByFramework(application).ShouldBeTrue(adapter);
            File.Delete(file);
        }
    }

    [Fact]
    public void Settings_that_say_nothing_are_ignored()
    {
        RunSettings settings = Load("<RunSettings><RunConfiguration><TestCaseFilter><![CDATA[ ]]></TestCaseFilter></RunConfiguration><MSTest><SettingsFile><![CDATA[ ]]></SettingsFile></MSTest></RunSettings>");

        Assert.Multiple(
            () => settings.AdapterFolders.ShouldBeEmpty(),
            () => settings.Filter.ShouldBeNull(),
            () => RunSettings.ForVsTest(settings, "results", forDiscovery: false).ShouldContain("<SettingsFile><![CDATA[ ]]></SettingsFile>", Case.Sensitive),
            () => RunSettings.ForVsTest(Load("<RunSettings><MSTest><SettingsFile></SettingsFile></MSTest></RunSettings>"), "results", forDiscovery: false).ShouldContain("<SettingsFile></SettingsFile>", Case.Sensitive));
    }

    [Fact]
    public void A_file_needs_a_name() => Assert.Multiple(
        () => Should.Throw<ArgumentNullException>(() => RunSettings.Load(null!)).ParamName.ShouldBe("path"),
        () => Should.Throw<ArgumentException>(() => RunSettings.Load("")).ParamName.ShouldBe("path"));

    [Fact]
    public void Each_kind_of_test_project_gets_its_own_file()
    {
        string application = Path.Combine(_root, "Shop.Tests.dll");
        StandIns.Compile(application, "public class Tests { }");
        var both = new ProjectRunSettings("vstest.xml", "mtp.xml");

        both.For(application).ShouldBe("mtp.xml");
        Write("", "testhost.dll");
        both.For(application).ShouldBe("vstest.xml");
    }
}
