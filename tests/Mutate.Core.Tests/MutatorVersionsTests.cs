namespace MutateNet.Core.Tests;

public sealed class MutatorVersionsTests
{
    [Theory]
    [InlineData("async.configure-await-capture", "async.configure-await-capture#2")]
    [InlineData("property.parallel.check-then-act", "property.parallel.check-then-act#2")]
    [InlineData("property.parallel.interlocked-to-plain", "property.parallel.interlocked-to-plain#2")]
    [InlineData("async.configure-await-release", "async.configure-await-release")]
    [InlineData("bool.false-to-true", "bool.false-to-true")]
    public void Only_a_mutator_whose_mutants_changed_gets_other_keys(string id, string key) => Assert.Equal(key, MutatorVersions.KeyOf(id));
}
