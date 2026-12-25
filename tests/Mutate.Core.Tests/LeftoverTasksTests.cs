namespace MutateNet.Core.Tests;

public sealed class LeftoverTasksTests
{
    [Theory]
    [InlineData("async.whenall-to-whenany", true)]
    [InlineData("async.whenany-to-whenall", false)]
    [InlineData("parallel.first-item-only", false)]
    public void Only_a_mutant_that_stops_waiting_leaves_tasks(string mutatorId, bool leaves) =>
        Assert.Equal(leaves, LeftoverTasks.Leaves(mutatorId));
}
