using System.Collections;
using System.Text.Json;
using MutateNet.Testing;

string folder = AppContext.BaseDirectory;
var call = new FakeCall
{
    Arguments = args,
    Directory = Environment.CurrentDirectory,
    Started = DateTime.UtcNow,
    Variables = Environment.GetEnvironmentVariables().Cast<DictionaryEntry>().ToDictionary(e => (string)e.Key, e => (string?)e.Value ?? ""),
};

FakeAnswer[] answers = JsonSerializer.Deserialize<FakeAnswer[]>(File.ReadAllText(Path.Combine(folder, "fake.json"))) ?? [];
FakeAnswer answer = answers.Where((a, i) => Applies(a, i)).FirstOrDefault() ?? new FakeAnswer { Error = "no answer for: " + string.Join(' ', args), ExitCode = 97 };

string? file = answer.FileVariable is { } variable ? Environment.GetEnvironmentVariable(variable)
    : answer.FileArgument is { } option && Array.IndexOf(args, option) is >= 0 and int at && at + 1 < args.Length ? args[at + 1]
    : null;
if (file is not null)
{
    File.WriteAllText(file, answer.FileText);
}

using (Stream output = Console.OpenStandardOutput())
{
    output.Write(System.Text.Encoding.UTF8.GetBytes(answer.Output));
}

using (Stream error = Console.OpenStandardError())
{
    error.Write(System.Text.Encoding.UTF8.GetBytes(answer.Error));
}

Thread.Sleep(answer.DelayMilliseconds);
call.Ended = DateTime.UtcNow;
Save(call);
return answer.ExitCode;

bool Applies(FakeAnswer answer, int index) =>
    (answer.WhenArgument is null || args.Contains(answer.WhenArgument))
    && (answer.WhenVariable is null || (answer.WhenVariable.Split('=', 2) is var pair && Environment.GetEnvironmentVariable(pair[0]) == pair[1]))
    && (answer.Times == 0 || Claim($"answer{index}-", answer.Times) is not null);

void Save(FakeCall finished)
{
    // Written under another name first, so a test never reads half a file.
    string path = Path.Combine(folder, $"{Guid.NewGuid():n}.tmp");
    File.WriteAllText(path, JsonSerializer.Serialize(finished));
    File.Move(path, Path.ChangeExtension(path, ".call"));
}

// Creating a file that must not exist yet is atomic, so calls that run at once never take the same turn.
string? Claim(string prefix, int times)
{
    for (int i = 0; i < times; i++)
    {
        try
        {
            string path = Path.Combine(folder, prefix + i);
            new FileStream(path, FileMode.CreateNew).Dispose();
            return path;
        }
        catch (IOException)
        {
            // Taken by an earlier call.
        }
    }

    return null;
}
