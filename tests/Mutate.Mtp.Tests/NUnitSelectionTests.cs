namespace MutateNet.Mtp.Tests;

public sealed class NUnitSelectionTests : IDisposable
{
    // As in NUnit 3.13 to 4.6, with what the rewrite looks for and nothing else. "Find" gives the methods of Shop.CartTests that are searched for tests.
    private const string NUnit = """
        using System;
        using System.Collections.Generic;
        using System.Reflection;

        namespace NUnit.Framework.Internal
        {
            internal class PreFilter
            {
                private class FilterElement
                {
                    public string Text;
                    public string ClassName;
                    public string MethodName;
                    public FilterElement(string text) { Text = text; int dot = text.LastIndexOf('.'); if (dot > 0) { ClassName = text.Substring(0, dot); MethodName = text.Substring(dot + 1); } }
                }

                private readonly List<FilterElement> _filters = new List<FilterElement>();
                public void Add(string text) => _filters.Add(new FilterElement(text));
                public bool IsMatch(Type type) => true;
                public bool IsMatch(Type type, MethodInfo method) => _filters.Count == 0 || _filters.Exists(f => f.ClassName == type.FullName && f.MethodName == method.Name);
            }

            public static class Search
            {
                private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy;
                private static string Find(params string[] names)
                {
                    var filter = new PreFilter();
                    foreach (string name in names) { filter.Add(name); }
                    MethodInfo[] found = Array.FindAll(typeof(Shop.CartTests).GetMethods(Any), m => m.DeclaringType != typeof(object) && filter.IsMatch(typeof(Shop.CartTests), m));
                    string[] methods = Array.ConvertAll(found, m => m.Name);
                    Array.Sort(methods, StringComparer.Ordinal);
                    return string.Join(",", methods);
                }

                public static string All() => Find();
                public static string ByName() => Find("Shop.CartTests.Adds");
                public static string Inherited() => Find("Shop.CartTests.Opens");
                public static string Private() => Find("Shop.CartTests.Cases");
                public static string Custom() => Find("Shop.CartTests.An empty cart");
                public static string CustomAndByName() => Find("Shop.CartTests.Adds", "Shop.CartTests.An empty cart");
                public static string OtherClass() => Find("Shop.OrderTests.An empty order");
                public static string NoClass() => Find("cart");
            }
        }

        namespace Shop
        {
            public class ShopTests { public void Opens() { } }
            public class CartTests : ShopTests { public void Adds() { } public void Removes() { } private static void Cases() { } }
        }
        """;

    private const string Every = "Adds,Cases,Opens,Removes";
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-nunit-").FullName;

    private string Library => Path.Combine(_root, NUnitSelection.FileName);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void A_name_that_is_no_method_has_every_method_of_its_class_searched()
    {
        StandIns.Compile(Library, NUnit, runtimeCore: true);
        (string, object[])[] searches = [.. ((string[])["All", "ByName", "Inherited", "Private", "Custom", "CustomAndByName", "OtherClass", "NoClass"]).Select(s => (s, Array.Empty<object>()))];
        const string Search = "NUnit.Framework.Internal.Search";

        // A stand-in only loads once it no longer says that it is signed.
        SandboxAssembly.TryRewrite(Library, _ => true).ShouldBeTrue();
        string[] before = StandIns.Call(Library, Search, searches);
        bool enabled = NUnitSelection.Enable(_root);
        string[] after = StandIns.Call(Library, Search, searches);

        Assert.Multiple(
            () => enabled.ShouldBeTrue(),
            () => before.ShouldBe([Every, "Adds", "Opens", "Cases", "", "Adds", "", ""]),
            () => after.ShouldBe([Every, "Adds", "Opens", "Cases", Every, Every, "", ""]));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not an assembly")]
    [InlineData("class Other { }")]
    [InlineData("namespace NUnit.Framework.Internal { class PreFilter { bool IsMatch(System.Type type) => true; } }")]
    [InlineData("namespace NUnit.Framework.Internal { class PreFilter { bool IsMatch(System.Type type, System.Reflection.MethodInfo method) => true; } }")]
    [InlineData("namespace NUnit.Framework.Internal { class PreFilter { System.Collections.Generic.List<Element> _filters; class Element { public string ClassName; } bool IsMatch(System.Type type, System.Reflection.MethodInfo method) => _filters == null; } }")]
    [InlineData("namespace NUnit.Framework.Internal { class PreFilter { System.Collections.Generic.List<Element> _filters; class Element { public string MethodName; } bool IsMatch(System.Type type, System.Reflection.MethodInfo method) => _filters == null; } }")]
    public void An_NUnit_that_is_not_as_expected_stays_as_it_is(string? source)
    {
        byte[]? before = null;
        if (source is not null)
        {
            if (source.StartsWith("not", StringComparison.Ordinal))
            {
                File.WriteAllText(Library, source);
            }
            else
            {
                StandIns.Compile(Library, source, runtimeCore: true);
            }

            before = File.ReadAllBytes(Library);
        }

        bool enabled = Should.NotThrow(() => NUnitSelection.Enable(_root));

        Assert.Multiple(
            () => enabled.ShouldBeFalse(),
            () => (File.Exists(Library) ? File.ReadAllBytes(Library) : null).ShouldBe(before));
    }

    [Theory]
    [InlineData("<RunSettings />", "<RunSettings><NUnit><PreFilter>true</PreFilter></NUnit></RunSettings>")]
    [InlineData("<RunSettings><NUnit><Seed>5</Seed><PreFilter>false</PreFilter></NUnit></RunSettings>", "<RunSettings><NUnit><Seed>5</Seed><PreFilter>true</PreFilter></NUnit></RunSettings>")]
    public void The_settings_of_the_user_stay_beside_the_filter(string settings, string expected) => NUnitSelection.With(settings).ShouldBe(expected);

    [Fact]
    public void The_filter_is_for_few_tests_that_it_finds()
    {
        var selection = new NUnitSelection();
        string[] ids = [.. Enumerable.Range(0, 201).Select(i => $"{i}")];

        bool few = selection.Finds(ids[..200]), many = selection.Finds(ids);
        selection.Missed(["7", "7"]);

        Assert.Multiple(
            () => few.ShouldBeTrue(),
            () => many.ShouldBeFalse(),
            () => selection.Finds(["6", "7"]).ShouldBeFalse(),
            () => selection.Finds(["6", "8"]).ShouldBeTrue());
    }
}
