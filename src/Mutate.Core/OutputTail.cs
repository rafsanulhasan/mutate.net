namespace MutateNet.Core;

/// <summary>The last lines a process wrote: an error comes last, after whatever the tests printed.</summary>
public sealed class OutputTail
{
    private const int MaxLines = 200;
    private readonly Queue<string> _lines = new();

    /// <summary>Adds a line; null (the end of a stream) adds nothing.</summary>
    public void Add(string? line)
    {
        if (line is null)
        {
            return;
        }

        lock (_lines)
        {
            _lines.Enqueue(line);
            if (_lines.Count > MaxLines)
            {
                _lines.Dequeue();
            }
        }
    }

    /// <summary>The lines, oldest first.</summary>
    public override string ToString()
    {
        lock (_lines)
        {
            return string.Join('\n', _lines);
        }
    }
}
