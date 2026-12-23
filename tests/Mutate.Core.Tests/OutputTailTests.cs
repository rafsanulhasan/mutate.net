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

    [Fact]
    public async Task Lines_from_several_streams_at_once_all_arrive_in_the_order_of_their_stream()
    {
        const int Lines = 20_000;
        var tail = new OutputTail();
        using var start = new Barrier(4);
        Task[] streams = [.. Enumerable.Range(0, 4).Select(stream => Task.Factory.StartNew(() =>
        {
            start.SignalAndWait();
            for (int i = 0; i < Lines; i++)
            {
                tail.Add($"{stream}:{i}");
            }
        }, TestContext.Current.CancellationToken, TaskCreationOptions.LongRunning, TaskScheduler.Default))];
        await Task.WhenAll(streams);

        string[] kept = tail.ToString().Split('\n');
        Assert.Equal(200, kept.Length);
        foreach (IGrouping<string, string> stream in kept.GroupBy(line => line.Split(':')[0]))
        {
            int[] numbers = [.. stream.Select(line => int.Parse(line.Split(':')[1], System.Globalization.CultureInfo.InvariantCulture))];
            Assert.Equal(Enumerable.Range(Lines - numbers.Length, numbers.Length), numbers);
        }
    }
}
