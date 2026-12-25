using System.Collections;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MutateNet.Testing;

if (args is ["fake-child"])
{
    Thread.Sleep(60_000);
    return 0;
}

string folder = AppContext.BaseDirectory;
var call = new FakeCall
{
    Program = Path.GetFileNameWithoutExtension(Environment.ProcessPath) ?? "",
    Arguments = args,
    Directory = Environment.CurrentDirectory,
    Started = DateTime.UtcNow,
    ProcessId = Environment.ProcessId,
    Variables = Environment.GetEnvironmentVariables().Cast<DictionaryEntry>().ToDictionary(e => (string)e.Key, e => (string?)e.Value ?? ""),
};

FakeAnswer[] answers = JsonSerializer.Deserialize<FakeAnswer[]>(File.ReadAllText(Path.Combine(folder, "fake.json"))) ?? [];
FakeAnswer answer = answers.Where((a, i) => Applies(a, i)).FirstOrDefault() ?? new FakeAnswer { Error = "no answer for: " + string.Join(' ', args), ExitCode = 97 };

if (answer.StartsChild)
{
    using Process child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["fake-child"]) { UseShellExecute = false })!;
    call.ChildId = child.Id;
}

Save("start", JsonSerializer.Serialize(call));
string? file = answer.FilePath is { } path ? path
    : answer.FileVariable is { } variable ? Environment.GetEnvironmentVariable(variable)
    : answer.FileArgument is { } option && Array.IndexOf(args, option) is >= 0 and int at && at + 1 < args.Length ? args[at + 1]
    : answer.FolderArgument is { } folderOption && Array.IndexOf(args, folderOption) is >= 0 and int before && before + 1 < args.Length ? Path.Combine(args[before + 1], answer.FileName)
    : answer.FolderVariable is { } folderVariable && Environment.GetEnvironmentVariable(folderVariable) is { } target ? Path.Combine(target, "fake.txt")
    : null;
if (file is not null)
{
    if (answer.FilePath is not null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
    }

    File.WriteAllText(file, answer.FileText);
}

using Stream output = Console.OpenStandardOutput();
using Stream error = Console.OpenStandardError();
Write(answer.Output, answer.Error);
Thread.Sleep(answer.DelayMilliseconds);
int exitCode = answer.Replies is { } replies ? Serve(replies) ?? answer.ExitCode : answer.ExitCode;
call.Ended = DateTime.UtcNow;
Save("call", JsonSerializer.Serialize(call));
return exitCode;

void Write(string text, string errorText)
{
    if (errorText.Length > 0)
    {
        error.Write(Encoding.UTF8.GetBytes(errorText));
    }

    if (text.Length > 0)
    {
        output.Write(Encoding.UTF8.GetBytes(text));
        output.Flush();
    }
}

int? Serve(FakeReply[] replies)
{
    using var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false), detectEncodingFromByteOrderMarks: false); // a byte order mark is part of the line
    while (input.ReadLine() is { } line)
    {
        Save("line", line);
        FakeReply? reply = replies.Where((r, i) => (r.WhenInput is null || line.Contains(r.WhenInput, StringComparison.Ordinal))
            && (r.Times == 0 || Claim($"reply{i}-", r.Times) is not null)).FirstOrDefault();
        if (reply is null)
        {
            continue;
        }

        if (reply.ClosesOutput)
        {
            output.Dispose();
            StandardStream.Close(1);
        }

        if (reply.ClosesError)
        {
            error.Dispose();
            StandardStream.Close(2);
        }

        Thread.Sleep(reply.DelayMilliseconds);
        Write(reply.Output.Replace("$id", Regex.Match(line, "\"id\":(-?[0-9]+)").Groups[1].Value, StringComparison.Ordinal), reply.Error);
        if (reply.ExitCode is not null)
        {
            return reply.ExitCode;
        }
    }

    return null;
}

bool Applies(FakeAnswer answer, int index) =>
    (answer.WhenArgument is null || args.Contains(answer.WhenArgument))
    && (answer.WhenVariable is null || (answer.WhenVariable.Split('=', 2) is var pair && Environment.GetEnvironmentVariable(pair[0]) == pair[1]))
    && (answer.Times == 0 || Claim($"answer{index}-", answer.Times) is not null);

void Save(string kind, string text)
{
    // Written under another name first, so a test never reads half a file.
    string saved = Path.Combine(folder, $"{DateTime.UtcNow.Ticks:d20}-{Guid.NewGuid():n}.tmp");
    File.WriteAllText(saved, text);
    File.Move(saved, Path.ChangeExtension(saved, kind));
}

// Creating a file that must not exist yet is atomic, so calls that run at once never take the same turn.
string? Claim(string prefix, int times)
{
    for (int i = 0; i < times; i++)
    {
        try
        {
            string turn = Path.Combine(folder, prefix + i);
            new FileStream(turn, FileMode.CreateNew).Dispose();
            return turn;
        }
        catch (IOException)
        {
            // Taken by an earlier call.
        }
    }

    return null;
}
