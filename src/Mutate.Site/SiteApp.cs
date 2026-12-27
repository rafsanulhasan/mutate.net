namespace MutateNet.Site;

/// <summary>The command: <c>dotnet run --project src/Mutate.Site [-- output-folder]</c>, from anywhere in the repository.</summary>
public static class SiteApp
{
    public static int Run(IReadOnlyList<string> args, string folder, TextWriter output, TextWriter error)
    {
        if (args.Count > 1 || args is [['-', ..]])
        {
            error.WriteLine("Usage: dotnet run --project src/Mutate.Site [-- <output folder>]   (default: artifacts/site)");
            return 2;
        }

        try
        {
            string root = FindRoot(folder);
            string target = args.Count == 0 ? Path.Combine(root, "artifacts", "site") : Path.GetFullPath(args[0], folder);
            if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any() && !File.Exists(Path.Combine(target, ".nojekyll")))
            {
                throw new SiteException($"{target} holds something else than a built site, so it is left alone");
            }

            int pages = new SiteBuilder(root).Build(target);
            output.WriteLine($"{pages} pages in {target}");
            return 0;
        }
        catch (SiteException e)
        {
            foreach (string problem in e.Problems)
            {
                error.WriteLine(problem);
            }

            return 1;
        }
    }

    private static string FindRoot(string folder)
    {
        for (string? root = folder; root is not null; root = Path.GetDirectoryName(root))
        {
            if (File.Exists(Path.Combine(root, "site", "site.json")))
            {
                return root;
            }
        }

        throw new SiteException($"{folder} is not in a repository with a site/site.json");
    }
}
