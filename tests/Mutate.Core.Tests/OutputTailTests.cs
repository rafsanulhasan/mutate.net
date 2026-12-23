namespace MutateNet.Core.Tests;

public sealed class OutputTailTests
{
    [Theory]
    [InlineData(200, 1)]
    [InlineData(201, 2)]
    [InlineData(500, 301)]
    public void Keeps_the_last_two_hundred_lines(int lines, int first)
    {
        var tail = new OutputTail();
        for (int i = 1; i <= lines; i++)
        {
            tail.Add("line " + i);
        }

        tail.Add(null);

        Assert.Equal(string.Join('\n', Enumerable.Range(first, 200).Select(i => "line " + i)), tail.ToString());
    }
}
