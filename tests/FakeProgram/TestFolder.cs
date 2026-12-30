namespace MutateNet.Testing;

/// <summary>Folders of tests that start programs.</summary>
public static class TestFolder
{
    /// <summary>
    /// Deletes a folder that a program ran from or in. Windows keeps its files locked for a moment after it ends, longer on a busy
    /// machine, so this tries again for up to ten seconds.
    /// </summary>
    public static void Delete(string folder)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                Directory.Delete(folder, recursive: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 100)
            {
                Thread.Sleep(100);
            }
        }
    }
}
