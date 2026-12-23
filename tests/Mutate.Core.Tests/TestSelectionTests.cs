namespace MutateNet.Core.Tests;

public sealed class TestFilterSyntaxTests
{
    private static TestInfo T(string name, params (string Key, string Value)[] traits) =>
        new(name, name, [.. traits.Select(t => new KeyValuePair<string, string>(t.Key, t.Value))]);

    private static string[] Selected(string expression, params string[] names) =>
        [.. names.Where(n => TestFilter.Parse(expression).Matches(T(n)))];

    [Theory]
    [InlineData("Orders", "Orders,NewOrders")]
    [InlineData("Orders|Ships", "Orders,Ships,NewOrders")]
    [InlineData("New&Orders", "NewOrders")]
    [InlineData("(Orders)", "Orders,NewOrders")]
    [InlineData("Name~New", "NewOrders")]
    [InlineData("Name=Ships", "Ships")]
    [InlineData("Orders, Ships", "Orders,Ships,NewOrders")]
    [InlineData(",Ships,", "Ships")]
    [InlineData("New*", "NewOrders")]
    [InlineData("*w?rders", "NewOrders")]
    [InlineData("w?rd", "")] // a pattern covers the whole name
    [InlineData("Ship*", "Ships")]
    [InlineData("Name=hip*", "")]
    [InlineData("Name=*Ship", "")]
    [InlineData("Name=SHIP*", "Ships")]
    [InlineData("Name=Ships|Name=Orders|Name~New", "Orders,Ships,NewOrders")]
    [InlineData("Name~e&Name~Order&Name~New", "NewOrders")]
    public void Terms_and_operators_select_names(string expression, string expected) =>
        Assert.Equal(expected.Split(',', StringSplitOptions.RemoveEmptyEntries), Selected(expression, "Orders", "Ships", "NewOrders"));

    [Theory]
    [InlineData(" ( Name=Ships ) ")]
    [InlineData("( Name=Ships ) & ( Name~S )")]
    [InlineData("( Name=x ) | ( Name=Ships )")]
    [InlineData("( ( Name=Ships ) )")]
    [InlineData("! ( Name=Orders )")]
    [InlineData("  !(Name=Orders)&Name~S")]
    [InlineData("Name = Ships ")]
    public void Spaces_around_groups_and_operators_mean_nothing(string expression) =>
        Assert.Equal(["Ships"], Selected(expression, "Orders", "Ships"));

    [Theory]
    [InlineData(@"a\=b, x", "a=b")]
    [InlineData(@"a\|b, x", "a|b")]
    [InlineData(@"a\=b|x", "a=b")]
    [InlineData(@"\(int\)", "M(int)")]
    [InlineData(@"Name=C:\\temp", @"C:\temp")]
    [InlineData(@"Name~temp\", @"C:\temp\")] // nothing to escape: a backslash
    [InlineData(@"temp\", @"C:\temp\")]
    public void An_escaped_character_is_text(string expression, string name) =>
        Assert.Equal([name], Selected(expression, "a", "b", "int", name));

    [Theory]
    [InlineData("!x|Ships", "Ships")]
    [InlineData("a!|Ships", "Ships,a!b")]
    [InlineData("Ships|!", "Ships,a!b")]
    public void An_exclamation_mark_without_an_operator_is_text(string expression, string expected) =>
        Assert.Equal(expected.Split(','), Selected(expression, "Ships", "a!b", "x"));

    [Fact]
    public void A_property_may_hold_an_escaped_operator()
    {
        TestInfo test = T("t", ("a=b", "1"), ("c", "2"));

        Assert.True(TestFilter.Parse(@"a\=b=1").Matches(test));
        Assert.False(TestFilter.Parse(@"a\=b=2").Matches(test));
        Assert.True(TestFilter.Parse(@"a\=b!=2").Matches(test));
    }

    [Fact]
    public void A_wildcard_covers_line_breaks_and_a_plain_value_equals_the_whole_name()
    {
        Assert.Equal(["Rows\nlast"], Selected("Name=Rows*last", "Rows\nlast", "Rows"));
        Assert.Equal(["Rows"], Selected("Name=rows", "Rows\n", "Rows"));
    }

    [Fact]
    public void A_category_is_a_category_trait_or_a_trait_without_a_value()
    {
        TestInfo test = T("t", ("TestCategory", "Slow"), ("category", "Db"), ("Integration", ""), ("Owner", "billing"));

        Assert.Equal(["Slow", "Db", "Integration"], TestFilter.Values(test, "Category"));
        Assert.Equal(["billing"], TestFilter.Values(test, "owner"));
        Assert.Empty(TestFilter.Values(test, "Team"));
        Assert.Empty(TestFilter.Values(test, "ClassName"));
        Assert.Equal(["t"], TestFilter.Values(test, "Name"));
    }

    [Theory]
    [InlineData("", "The test filter is empty.")]
    [InlineData(" \t", "The test filter is empty.")]
    [InlineData(" , ", "The test filter is empty.")]
    [InlineData("(a) b", "Test filter '(a) b': unexpected 'b' at position 5.")]
    [InlineData("a=b)", "Test filter 'a=b)': a ')' with no '(' before it at position 4.")]
    [InlineData("a=b& ", "Test filter 'a=b& ': a condition is missing at position 6.")]
    [InlineData("a=b||c", "Test filter 'a=b||c': a condition is missing at position 5.")]
    [InlineData("a|(b=c", "Test filter 'a|(b=c': the '(' is not closed at position 3.")]
    [InlineData("a|=c", "Test filter 'a|=c': a property name is missing before the operator at position 3.")]
    [InlineData("a|b c=d", "Test filter 'a|b c=d': 'b c' is not a property name at position 3.")]
    [InlineData("a=b(c)", @"Test filter 'a=b(c)': a '(' inside a value (escape it as \( ) at position 4.")]
    public void An_error_says_what_is_wrong_and_where(string expression, string message)
    {
        Assert.Equal(message, Assert.Throws<FormatException>(() => TestFilter.Parse(expression)).Message);
        Assert.False(TestFilter.TryParse(expression, out TestFilter? filter, out string? error));
        Assert.Null(filter);
        Assert.Equal(message, error);
    }

    [Fact]
    public void A_parsed_filter_keeps_its_expression()
    {
        Assert.True(TestFilter.TryParse(" a | b ", out TestFilter? filter, out string? error));
        Assert.Null(error);
        Assert.Equal(" a | b ", filter!.Expression);
        Assert.Equal(" a | b ", filter.ToString());
        Assert.Equal("test", Assert.Throws<ArgumentNullException>(() => filter.Matches(null!)).ParamName);
        Assert.Equal("expression", Assert.Throws<ArgumentNullException>(() => TestFilter.Parse(null!)).ParamName);
    }
}

public sealed class TestLibraryDetectionTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-detect-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Project(string name, params (string File, string Text)[] files)
    {
        foreach ((string file, string text) in files.Append((name + ".csproj", "<Project />")))
        {
            string path = Path.Combine(_root, name, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }

        return Path.Combine(_root, name, name + ".csproj");
    }

    private static string[] Lines(IReadOnlyList<TestLibraryMatch> matches) =>
        [.. matches.Select(m => $"{m.Library}: {string.Join(' ', m.Patterns.Select(p => p.Split('.')[1]))}")];

    [Fact]
    public void The_projects_add_up_by_library()
    {
        string[] projects =
        [
            Project("One", ("A.cs", "using FsCheck; new Thread(f)")),
            Project("Two", ("B.cs", "using CsCheck;"), ("C.cs", "Check.Hash(h)")),
            Project("Three", ("D.FS", "open CsCheck"), ("E.cs", "x.GetHashCode()")),
        ];

        Assert.Equal(["CsCheck: algebra equality regression", "FsCheck: algebra parallel"], Lines(TestLibraryMutators.Detect(projects)));
    }

    [Theory]
    [InlineData("bin/A.cs")]
    [InlineData("OBJ/A.cs")]
    [InlineData("sub/node_modules/deep/A.cs")]
    [InlineData(".git/A.cs")]
    [InlineData(".vs/A.cs")]
    [InlineData(".mutate/A.cs")]
    [InlineData("notes.txt")]
    public void Output_folders_and_other_files_do_not_count(string file) =>
        Assert.Empty(TestLibraryMutators.Detect([Project("Tests", (file, "using CsCheck;"))]));

    [Theory]
    [InlineData("sub/deep/A.cs")]
    [InlineData(".hidden/A.fs")]
    public void Sources_in_other_folders_do(string file) =>
        Assert.Equal(["CsCheck: algebra"], Lines(TestLibraryMutators.Detect([Project("Tests", (file, "using CsCheck;"))])));

    [Fact]
    public void A_file_that_cannot_be_read_is_left_out()
    {
        string project = Project("Tests", ("A.cs", "using CsCheck; x.GetHashCode()"), ("B.cs", "using CsCheck;"));
        using FileStream held = new(Path.Combine(_root, "Tests", "A.cs"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        Assert.Equal(["CsCheck: algebra"], Lines(TestLibraryMutators.Detect([project])));
    }

    [Fact]
    public void Any_one_threaded_or_timed_pattern_is_enough() =>
        Assert.True(TestLibraryMutators.HasThreadedTests(MutationFilter.All with { IncludeMutators = ["time.*", "property.parallel.*"] }));

    [Fact]
    public void Arguments_are_required()
    {
        Assert.Equal("testProjects", Assert.Throws<ArgumentNullException>(() => TestLibraryMutators.Detect(null!)).ParamName);
        Assert.Equal("filter", Assert.Throws<ArgumentNullException>(() => TestLibraryMutators.Include(null!, [])).ParamName);
        Assert.Equal("matches", Assert.Throws<ArgumentNullException>(() => TestLibraryMutators.Include(MutationFilter.All, null!)).ParamName);
        Assert.Equal("filter", Assert.Throws<ArgumentNullException>(() => TestLibraryMutators.HasThreadedTests(null!)).ParamName);
    }
}

public sealed class TestStagesLimitTests
{
    private static IReadOnlyList<int> Split(double overhead, params double[] ms) =>
        TestStages.Split([.. ms.Select(TimeSpan.FromMilliseconds)], TimeSpan.FromMilliseconds(overhead));

    [Fact]
    public void The_first_stage_holds_the_overhead_or_20_ms_whichever_is_more()
    {
        // 15 + 10 fits into 30 ms, not into 20.
        Assert.Equal([2, 3], Split(30, 15, 10, 90));
        Assert.Equal([1, 3], Split(10, 15, 10, 90));
    }

    [Fact]
    public void A_stage_may_be_filled_up_to_its_limit() => Assert.Equal([2, 3], Split(20, 10, 10, 30));

    [Fact]
    public void A_tail_as_long_as_the_overhead_is_worth_a_request() => Assert.Equal([1, 2], Split(20, 15, 20));

    [Fact]
    public void A_short_tail_joins_the_stage_before_it_not_the_first() => Assert.Equal([1, 3], Split(20, 15, 130, 15));

    [Fact]
    public void A_time_below_zero_counts_as_none()
    {
        // The clock went back during the first test.
        Assert.Equal([2, 3], Split(20, -1000, 15, 100));
        Assert.Equal([1, 3], Split(20, 15, 100, -1000));
    }

    [Fact]
    public void Durations_are_required() =>
        Assert.Equal("durations", Assert.Throws<ArgumentNullException>(() => TestStages.Split(null!, TimeSpan.Zero)).ParamName);
}
