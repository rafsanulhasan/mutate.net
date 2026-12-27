namespace MutateNet.Site.Tests;

public sealed class DemoTests : IDisposable
{
    private readonly TestRepository _repository = new();

    public void Dispose() => _repository.Dispose();

    [Fact]
    public void Shows_the_code_of_the_sample_with_the_first_survivor_in_it() => Should.NotThrow(() => Demo.ToHtml(_repository.Root)).ShouldBe("""
        <pre tabindex="0"><code><i>2</i><span class="word">case</span> <span class="text">&quot;sin&quot;</span>:
        <i>3</i>    <span class="word">return</span> <span class="site" data-line="3" data-original="Math.Sin">Math.Sin</span>(x);
        <i>4</i>  <span class="word">case</span> <span class="text">&quot;cos&quot;</span>:
        <i>5</i>      <span class="word">return</span> <span class="site" data-line="5" data-original="Math.Cos"><ins>Math.Cosh</ins></span>(x);
        </code></pre>
        <div class="mutants" role="group" aria-label="Mutants">
        <button type="button" class="killed" aria-pressed="false" data-line="3" data-replacement="Math.Cos" data-unit="Calls(x: &quot;1.5&quot;)" data-all="Calls(x: &quot;1.5&quot;)">Math.Sin → Math.Cos</button>
        <button type="button" class="survived" aria-pressed="true" data-line="5" data-replacement="Math.Cosh" data-unit="" data-all="Triangle">Math.Cos → Math.Cosh</button>
        <button type="button" class="survived" aria-pressed="false" data-line="5" data-replacement="Math.Tan" data-unit="" data-all="">Math.Cos → Math.Tan</button>
        </div>

        """, StringCompareShould.IgnoreLineEndings);

    [Theory]
    [InlineData("N.Tests.Calls(x: \"1.5\")", "Calls(x: \"1.5\")")]
    [InlineData("N.Tests.Calls", "Calls")]
    [InlineData("Calls", "Calls")]
    [InlineData("Calls(1.5)", "Calls(1.5)")]
    [InlineData("N.Calls(1.5, (2))", "Calls(1.5, (2))")]
    [InlineData("(a.b)", "(a.b)")]
    public void Names_a_test_without_its_class(string test, string name) => Demo.ShortName(test).ShouldBe(name);

    [Theory]
    [InlineData("Functions.cs", "Math.Cos", "Math.Tan", "site/demo.json: line 5 of Functions.cs has no Math.Cos any more. Take the verdicts from a new run.")]
    [InlineData("site/demo.json", "\"line\": 5", "\"line\": 6", "site/demo.json: line 6 of Functions.cs has no Math.Cos any more. Take the verdicts from a new run.")]
    [InlineData("site/demo.json", "\"unit\": null", "\"unit\": \"T\"", "site/demo.json: no mutant survives the unit tests")]
    public void Says_when_the_verdicts_do_not_fit_the_sample(string file, string old, string text, string problem)
    {
        _repository.Replace(file, old, text);

        Should.Throw<SiteException>(() => Demo.ToHtml(_repository.Root)).Message.ShouldBe(problem);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("{ \"start\": 1 }")]
    [InlineData("{ \"source\": null, \"start\": 1, \"mutants\": [] }")]
    public void Says_when_the_file_cannot_be_read(string json)
    {
        _repository.Write("site/demo.json", json);

        Should.Throw<SiteException>(() => Demo.ToHtml(_repository.Root)).Message.ShouldStartWith("site/demo.json: ");
    }
}
