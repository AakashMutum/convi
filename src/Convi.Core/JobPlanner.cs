namespace Convi.Core;

public static class JobPlanner
{
    /// <summary>
    /// Splits a request into worker jobs: one per input, or a single job when
    /// the target combines its inputs. Inputs that the target cannot take are
    /// left out.
    /// </summary>
    public static IReadOnlyList<JobRequest> Plan(Target target, IEnumerable<string> inputs, string outputFolder, JobOptions options,
        Dictionary<string, string>? parameters = null)
    {
        var files = inputs
            .Where(p => target.AcceptsKind(Formats.KindOf(p)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (files.Length == 0) return [];

        if (target.Combines)
            return [Make(target, files, outputFolder, options, parameters)];

        return files.Select(f => Make(target, [f], outputFolder, options, parameters)).ToList();
    }

    private static JobRequest Make(Target t, string[] files, string folder, JobOptions o, Dictionary<string, string>? p) => new()
    {
        Id = Guid.NewGuid().ToString("N")[..12],
        TargetId = t.Id,
        Inputs = files,
        OutputFolder = folder,
        Options = o,
        Parameters = p,
    };
}
