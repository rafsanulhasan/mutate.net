using MutateNet.Testing;

namespace MutateNet.Java.Tests;

public sealed class JavaProjectTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-java-").FullName;

    public void Dispose() => TestFolder.Delete(_root);

    private string Pom(string folder, string content = "")
    {
        string path = Path.GetFullPath(folder, _root);
        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, "pom.xml"), $"<project xmlns=\"http://maven.apache.org/POM/4.0.0\"><parent><artifactId>parent</artifactId></parent><artifactId>{Path.GetFileName(path)}</artifactId>{content}</project>");
        return path;
    }

    [Theory]
    [InlineData("/m2/junit-platform-engine-1.13.4.jar", "junit-platform-engine")]
    [InlineData("junit-4.13.2.jar", "junit")]
    [InlineData("guava-33.0.0-jre.jar", "guava")]
    [InlineData("target/classes", "classes")]
    [InlineData("odd-.jar", "odd-")]
    [InlineData("-5.jar", "")]
    public void An_artifacts_name_ends_where_the_version_starts(string jar, string name) => Assert.Equal(name, JavaBuildTool.ArtifactOf(jar));

    [Theory]
    [InlineData("junit-jupiter-api-5.11.4.jar junit-jupiter-engine-5.11.4.jar junit-platform-engine-1.11.4.jar", "junit-platform-engine:1.11.4 junit-platform-launcher:1.11.4")]
    [InlineData("junit-jupiter-api-5.12.0.jar", "junit-jupiter-engine:5.12.0 junit-platform-engine:1.12.0 junit-platform-launcher:1.12.0")]
    [InlineData("junit-jupiter-engine-6.0.1.jar", "junit-platform-engine:6.0.1 junit-platform-launcher:6.0.1")]
    [InlineData("junit-4.13.2.jar hamcrest-core-1.3.jar", "junit-vintage-engine:5.13.4 junit-platform-engine:1.13.4 junit-platform-launcher:1.13.4")]
    [InlineData("testng-7.10.2.jar", "testng-engine:1.0.5 junit-platform-engine:1.13.4 junit-platform-launcher:1.13.4")]
    [InlineData("junit-jupiter-engine-5.11.4.jar junit-platform-launcher-1.11.4.jar", "")]
    [InlineData("junit-jupiter-api-5.10.0.jar junit-jupiter-engine-5.11.4.jar", "junit-platform-engine:1.11.4 junit-platform-launcher:1.11.4")]
    [InlineData("junit-jupiter-engine-5.11.4.jar junit-platform-engine-1.12.0.jar", "junit-platform-engine:1.12.0 junit-platform-launcher:1.12.0")]
    [InlineData("junit-4.13.2.jar junit-platform-engine-1.9.0.jar", "junit-platform-engine:1.9.0 junit-platform-launcher:1.9.0")]
    [InlineData("junit-dep-4.10.jar junit-platform-launcher-1.13.4.jar", "junit-vintage-engine:5.13.4")]
    [InlineData("junit-jupiter-api.jar junit-platform-launcher-1.13.4.jar", "junit-jupiter-engine:")]
    public void The_tests_get_what_the_JUnit_Platform_needs(string jars, string missing) =>
        Assert.Equal(missing, string.Join(' ', JavaBuildTool.MissingArtifacts(jars.Split(' ')).Select(a => a[(a.IndexOf(':', StringComparison.Ordinal) + 1)..])));

    [Fact]
    public void A_project_without_a_test_framework_is_an_error() =>
        Assert.Contains("no JUnit 5, JUnit 4 or TestNG", Assert.Throws<InvalidOperationException>(() => JavaBuildTool.MissingArtifacts(["guava-33.0.0-jre.jar"])).Message, StringComparison.Ordinal);

    [Fact]
    public void A_pom_says_its_name_modules_and_folders()
    {
        string folder = Pom("app", "<modules><module>a</module><other>no</other></modules><build><sourceDirectory>${project.basedir}/java</sourceDirectory><plugins><plugin><module>no</module></plugin></plugins></build><profiles><profile><modules><module> b </module></modules></profile></profiles>");

        MavenPom pom = MavenPom.Read(Path.Combine(folder, "pom.xml"));

        Assert.Equal(("app", "java", null), (pom.ArtifactId, pom.SourceDirectory, pom.TestSourceDirectory));
        Assert.Equal(["a", "b"], pom.Modules);
    }

    [Fact]
    public void The_reactor_starts_at_the_topmost_pom_that_lists_the_module()
    {
        string top = Pom("top", "<modules><module>libs</module></modules>");
        Pom("top/libs", "<modules><module>other</module><module>deep/one/pom.xml</module></modules>");
        string one = Pom("top/libs/deep/one");
        string other = Pom("top/other");

        Assert.Equal(top, JavaBuildTool.ReactorRoot(one));
        Assert.Equal(other, JavaBuildTool.ReactorRoot(other));
    }

    [Theory]
    [InlineData("CalculatorTest", true)]
    [InlineData("bank.TestMoney", true)]
    [InlineData("bank.MoneyTests", true)]
    [InlineData("bank.MoneyTestCase", true)]
    [InlineData("bank.MoneyIT", false)]
    [InlineData("bank.tests.Fixtures", false)]
    public void Maven_projects_run_the_classes_Surefire_runs(string name, bool runs) =>
        Assert.Equal(runs, System.Text.RegularExpressions.Regex.IsMatch(name, JavaBuildTool.SurefireClasses));

    [Fact]
    public void A_class_file_says_which_Java_it_is_for()
    {
        File.WriteAllBytes(Path.Combine(_root, "module-info.class"), [0]);
        Assert.Null(ClassVersion.Of([_root, Path.Combine(_root, "none")]));

        File.WriteAllBytes(Path.Combine(_root, "A.class"), [0xCA, 0xFE]);
        ClassVersion.Of([_root]).ShouldBeNull();

        File.WriteAllBytes(Path.Combine(_root, "A.class"), [0xCA, 0xFE, 0xBA, 0xBE, 0, 0, 0, 61, 0]);
        Assert.Equal(new ClassVersion(17, false), ClassVersion.Of([_root]));

        File.WriteAllBytes(Path.Combine(_root, "A.class"), [0xCA, 0xFE, 0xBA, 0xBE, 0xFF, 0xFF, 0, 65, 0]);
        Assert.Equal(new ClassVersion(21, true), ClassVersion.Of([_root]));

        // The first class counts, and only classes do.
        string other = Path.Combine(_root, "other");
        string notes = Path.Combine(_root, "notes");
        Directory.CreateDirectory(other);
        Directory.CreateDirectory(notes);
        File.WriteAllText(Path.Combine(notes, "notes.txt"), "Not a class at all.");
        File.WriteAllBytes(Path.Combine(other, "B.class"), [0xCA, 0xFE, 0xBA, 0xBE, 0xFF, 0, 1, 0]);
        ClassVersion.Of([notes, other, _root]).ShouldBe(new ClassVersion(212, false));
    }

    [Fact]
    public void Hits_are_read_as_ids_and_counts() =>
        Assert.Equal([new(1, 2), new(30, 4)], JavaTestRunner.Hits("1:2 30:4 "));
}
