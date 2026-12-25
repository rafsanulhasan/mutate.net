using MutateNet.Tree;

namespace MutateNet.Cpp.Tests;

public sealed class CTestTests
{
    private static CTest Read(string properties) =>
        Assert.Single(CTest.Read($$"""{"tests":[{"name":"t","command":["/b/t","x"],"properties":[{{properties}}]}]}""", "/b"));

    [Fact]
    public void A_plain_test_runs_in_the_build_folder()
    {
        CTest test = Read("");

        Assert.Equal(("t", "/b", true), (test.Name, test.Directory, test.IsPlain));
        Assert.Equal(["/b/t", "x"], test.Command);
        Assert.True(test.Passed(0, ""));
        Assert.False(test.Passed(1, ""));
    }

    [Fact]
    public void Properties_decide_what_passes()
    {
        CTest fails = Read("""{"name":"WILL_FAIL","value":true}""");
        Assert.Equal((false, true, false), (fails.Passed(0, ""), fails.Passed(3, ""), fails.IsPlain));

        CTest prints = Read("""{"name":"PASS_REGULAR_EXPRESSION","value":["done","ok"]}""");
        Assert.Equal((true, false), (prints.Passed(1, "all ok"), prints.Passed(0, "")));

        CTest silent = Read("""{"name":"FAIL_REGULAR_EXPRESSION","value":["bad"]}""");
        Assert.Equal((true, false, false), (silent.Passed(0, ""), silent.Passed(0, "bad"), silent.Passed(1, "")));

        CTest skips = Read("""{"name":"SKIP_RETURN_CODE","value":77}""");
        Assert.Equal((true, false), (skips.Passed(77, ""), skips.Passed(1, "")));
    }

    [Fact]
    public void Folder_labels_and_environment_come_along()
    {
        CTest test = Read("""{"name":"WORKING_DIRECTORY","value":"/w"},{"name":"LABELS","value":["slow"]},{"name":"ENVIRONMENT","value":["A=1=2"]}""");

        Assert.Equal("/w", test.Directory);
        Assert.Equal(["slow"], test.Labels);
        Assert.Equal("1=2", test.Environment["A"]);
    }

    [Fact]
    public void Disabled_tests_are_left_out_and_missing_programs_are_an_error()
    {
        Assert.Empty(CTest.Read("""{"tests":[{"name":"t","properties":[{"name":"DISABLED","value":true}]}]}""", "/b"));
        Assert.Equal("The program of the test t was not built.", Assert.Throws<InvalidOperationException>(() => CTest.Read("""{"tests":[{"name":"t"}]}""", "/b")).Message);
    }

    [Fact]
    public void Environment_changes_apply_in_order()
    {
        string separator = Path.PathSeparator.ToString();
        IReadOnlyDictionary<string, string?> environment = CTest.ReadEnvironment(
            ["P=b", "S=x", "GONE=1"],
            ["P=path_list_prepend:a", "P=path_list_append:c", "S=string_append:y", "S=string_prepend:w", "GONE=unset:", "N=set:n:m", "L=cmake_list_append:1", "L=cmake_list_append:2", "L=cmake_list_prepend:0", "L=cmake_list_prepend:", "L=reset", "NEW=path_list_prepend"]);

        Assert.Multiple(
            () => environment["P"].ShouldBe($"a{separator}b{separator}c"),
            () => (environment["S"], environment["GONE"], environment["N"], environment["L"]).ShouldBe(("wxy", null, "n:m", "0;1;2")),
            () => environment["NEW"].ShouldBe(""));
    }

    [Fact]
    public void Errors_of_GCC_and_Clang_have_a_line_and_a_column()
    {
        const string Output = """
            [1/2] Building CXX object a.o
            /p/src/a.cpp: In function 'int f()':
            /p/src/a.cpp:3:14: error: no match for 'operator-'
                3 | return a - b;
            /p/src/a.cpp:9:2: warning: unused
            /p/src/b.c:7:1: fatal error: stop
            /p/src/a.cpp:3:14: note: candidate
            """;

        Assert.Equal(
            [new SourceError("src/a.cpp", 3, 14, "no match for 'operator-'"), new SourceError("src/b.c", 7, 1, "stop")],
            CppLanguageModule.ReadErrors(Output, "/p"));
    }

    [Fact]
    public void An_error_in_a_library_is_where_the_project_uses_it()
    {
        const string Output = """
            /usr/include/c++/13/numeric:140:22: error: no match for 'operator-'
            /p/src/a.cpp:12:30:   required from here
            """;

        Assert.Equal([new SourceError("src/a.cpp", 12, 30, "required from here")], CppLanguageModule.ReadErrors(Output, "/p"));
    }

    [Fact]
    public void An_error_in_an_assembly_macro_is_also_where_the_macro_is_used()
    {
        const string Output = """
            /p/f.s:9: Info: macro invoked from here
            /p/f.s:3: Error: no such instruction: `subqx'
            /p/f.s:12: Info: macro invoked from here
            /p/f.s:20: Error: junk
            """;

        CppLanguageModule.ReadErrors(Output, "/p").ShouldBe([
                new SourceError("f.s", 9, 0, "Info: macro invoked from here"),
                new SourceError("f.s", 3, 0, "no such instruction: `subqx'"),
                new SourceError("f.s", 12, 0, "no such instruction: `subqx'"),
                new SourceError("f.s", 20, 0, "junk"),
            ]);
    }

    [Fact]
    public void Errors_of_MSVC_are_in_parentheses() =>
        Assert.Equal(
            [new SourceError("src/a.cpp", 3, 14, "'-': no operator"), new SourceError("src/a.cpp", 5, 0, "syntax")],
            CppLanguageModule.ReadErrors("/p/src/a.cpp(3,14): error C2676: '-': no operator\n/p/src/a.cpp(5): error C2059: syntax\n", "/p"));

    [Fact]
    public void GoogleTest_lists_suites_and_their_tests() =>
        Assert.Equal(
            ["Money.Adds", "Money.Rounds", "All/Fee.Is/0"],
            CppTestRunner.ReadTestList("Running main() from gtest_main.cc\nMoney.\n  Adds\n  Rounds\n  DISABLED_Later\nAll/Fee.\n  Is/0  # GetParam() = 5\nOther.  # TypeParam = int\n"));

    [Fact]
    public void The_highest_count_of_a_mutant_counts() =>
        Assert.Equal([new(1, 4), new(2, 1), new(3, int.MaxValue)], CppTestRunner.ReadCoverage(["1 1", "1 2", "2 1", "1 4", "1", "x 2", "3 4294967295", ""]));

    [Fact]
    public void Tests_after_a_disabled_one_and_switches_that_are_off_count()
    {
        IReadOnlyList<CTest> tests = CTest.Read("""
            {"tests":[
              {"name":"off","properties":[{"name":"DISABLED","value":true}]},
              {"name":"on","command":["/b/t"],"properties":[{"name":"DISABLED","value":false},{"name":"WILL_FAIL","value":false},{"name":"LABELS","value":"slow"},
                {"name":"ENVIRONMENT","value":["A=1"]},{"name":"ENVIRONMENT_MODIFICATION","value":["A=string_append:2"]}]}]}
            """, "/b");

        CTest test = tests.ShouldHaveSingleItem();
        Assert.Multiple(
            () => (test.Name, test.WillFail).ShouldBe(("on", false)),
            () => test.Labels.ShouldBe(["slow"]),
            () => test.Environment["A"].ShouldBe("12"));
    }

    [Fact]
    public void Environment_changes_start_from_the_variables_of_this_process()
    {
        IReadOnlyDictionary<string, string?> environment = CTest.ReadEnvironment(
            ["A=x"], ["PATH=string_append:+", "A=path_list_append:", "MUTATE_NO_SUCH_VARIABLE=path_list_prepend:y"]);

        Assert.Multiple(
            () => environment["PATH"].ShouldBe(Environment.GetEnvironmentVariable("PATH") + "+"),
            () => environment["A"].ShouldBe("x"),
            () => environment["MUTATE_NO_SUCH_VARIABLE"].ShouldBe("y"));
    }
}
