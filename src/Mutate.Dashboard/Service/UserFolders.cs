namespace MutateNet.Dashboard;

/// <summary>Where the current user's programs keep their files.</summary>
/// <param name="Home">The home folder.</param>
/// <param name="Settings"><c>~/.config</c> on Linux, <c>%AppData%</c> on Windows.</param>
/// <param name="Data"><c>~/.local/share</c> on Linux, <c>%LocalAppData%</c> on Windows.</param>
internal sealed record UserFolders(string Home, string Settings, string Data)
{
    /// <summary>This user's, whether or not the folders exist yet.</summary>
    public static UserFolders Current => new(
        Folder(Environment.SpecialFolder.UserProfile),
        Folder(Environment.SpecialFolder.ApplicationData),
        Folder(Environment.SpecialFolder.LocalApplicationData));

    private static string Folder(Environment.SpecialFolder folder) => Environment.GetFolderPath(folder, Environment.SpecialFolderOption.DoNotVerify);
}
