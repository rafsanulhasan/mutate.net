using System.Reflection;
using MutateNet.Compiled;
using MutateNet.Core;
using MutateNet.Cpp;
using MutateNet.CSharp;
using MutateNet.FSharp;
using MutateNet.Go;
using MutateNet.Java;
using MutateNet.JavaScript;
using MutateNet.Mtp;
using MutateNet.Php;
using MutateNet.Python;
using MutateNet.Rust;
using NetArchTest.Rules;
using Shouldly;

namespace MutateNet.Architecture.Tests;

/// <summary>The design of mutate.net itself, with NetArchTest: a language-neutral core, and languages that do not know each other.</summary>
public sealed class DesignTests
{
    private static readonly Assembly[] Languages =
    [
        typeof(CSharpLanguageModule).Assembly, typeof(FSharpLanguageModule).Assembly, typeof(JavaScriptLanguageModule).Assembly,
        typeof(RustLanguageModule).Assembly, typeof(GoLanguageModule).Assembly, typeof(PythonLanguageModule).Assembly, typeof(JavaLanguageModule).Assembly,
        typeof(CppLanguageModule).Assembly, typeof(PhpLanguageModule).Assembly, typeof(CompiledLanguageModule).Assembly,
    ];

    private static readonly string[] Namespaces = [.. Languages.Select(l => l.GetName().Name!.Replace("Mutate.", "MutateNet.", StringComparison.Ordinal))];

    public static TheoryData<string> LanguageNamespaces => [.. Namespaces];

    [Fact]
    public void The_core_knows_no_language_compiler_or_test_platform() =>
        Check(Types.InAssembly(typeof(ILanguageModule).Assembly)
            .ShouldNot().HaveDependencyOnAny([.. Namespaces, "MutateNet.Mtp", "MutateNet.Cli", "Microsoft.CodeAnalysis", "FSharp.Compiler"]));

    [Theory]
    [MemberData(nameof(LanguageNamespaces))]
    public void Languages_do_not_use_each_other_the_test_platform_or_the_command_line(string language) =>
        Check(Types.InAssembly(Languages[Array.IndexOf(Namespaces, language)])
            .ShouldNot().HaveDependencyOnAny([.. Namespaces.Where(n => n != language), "MutateNet.Mtp", "MutateNet.Cli"]));

    [Fact]
    public void The_test_platform_uses_no_language() =>
        Check(Types.InAssembly(typeof(MtpTestRunner).Assembly).ShouldNot().HaveDependencyOnAny(Namespaces));

    [Fact]
    public void Language_modules_and_test_runners_are_named_after_what_they_are()
    {
        Types types = Types.InAssemblies([.. Languages, typeof(MtpTestRunner).Assembly]);

        Assert.Multiple(
            () => Check(types.That().ImplementInterface(typeof(ILanguageModule)).Should().HaveNameEndingWith("LanguageModule")),
            () => Check(types.That().ImplementInterface(typeof(ITestRunner)).Should().HaveNameEndingWith("TestRunner")));
    }

    [Fact]
    public void Mutators_of_CSharp_are_sealed_internal_and_in_their_namespace() =>
        Check(Types.InAssembly(typeof(CSharpLanguageModule).Assembly).That().AreClasses().And().HaveNameEndingWith("Mutator")
            .Should().BeSealed().And().NotBePublic().And().ResideInNamespace("MutateNet.CSharp.Mutators"));

    private static void Check(ConditionList rule)
    {
        NetArchTest.Rules.TestResult result = rule.GetResult();
        (result.FailingTypeNames ?? []).ShouldBeEmpty();
        result.IsSuccessful.ShouldBeTrue();
    }
}
