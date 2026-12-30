using MutateNet.Core;

namespace MutateNet.Cli;

/// <summary>Leaves out the mutants of a run that its code and settings leave out, and tells what is wrong with those.</summary>
internal sealed class LeftOutMutants(string currentDirectory)
{
    private readonly MutantSuppressor _suppressor = new(MutatorNames.Unknown);

    /// <summary>The mutants of a project that the run is about, with those left out marked.</summary>
    public MutationBuildResult Apply(MutationBuildResult result, MutationFilter filter)
    {
        if (result.Errors.Count > 0)
        {
            return result;
        }

        string directory = Path.GetDirectoryName(Path.GetFullPath(result.ProjectPath))!;
        return _suppressor.Apply(result, filter, file =>
        {
            if (result.SourceTexts.TryGetValue(file, out string? text))
            {
                return text;
            }

            string path = Path.Combine(directory, file);
            return File.Exists(path) ? File.ReadAllText(path) : null;
        });
    }

    /// <summary>Prints what is wrong; false when the run cannot go on.</summary>
    public bool Check(TextWriter error)
    {
        IReadOnlyList<ExclusionProblem> problems = _suppressor.Problems;
        foreach (ExclusionProblem problem in problems.OrderBy(p => !p.IsError))
        {
            string text = (Path.IsPathRooted(problem.File) ? problem with { File = Path.GetRelativePath(currentDirectory, problem.File).Replace('\\', '/') } : problem).ToString();
            error.WriteLine(problem.IsError ? text : $"warning: {text}");
        }

        return !problems.Any(p => p.IsError);
    }
}
