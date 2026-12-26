namespace Shouldly;

/// <summary><see cref="Should.NotThrowAsync(Func{Task})"/> for a call whose result the test goes on with.</summary>
internal static class ShouldSucceed
{
    public static async Task<T> NotThrowAsync<T>(Func<Task<T>> call)
    {
        T result = default!;
        await Should.NotThrowAsync(async () => result = await call());
        return result;
    }
}
