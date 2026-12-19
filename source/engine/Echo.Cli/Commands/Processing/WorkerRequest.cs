using Echo.Host;
using Echo.Models;

namespace Echo.Cli.Commands.Processing;

internal static class WorkerRequest
{
    public static void Pin(HostJob job, ProjectData snapshot)
    {
        if (!job.Arguments.Contains("--revision"))
        {
            job.Arguments.AddRange(["--revision", snapshot.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
        }

        if (!job.Arguments.Contains("--project-id"))
        {
            job.Arguments.AddRange(["--project-id", snapshot.Id]);
        }
    }

    public static HostJob Create(string project, Arguments arguments, string? resume)
    {
        var options = new List<string>();
        foreach (var option in arguments.Options)
        {
            if (option.Key is "project" or "job-id" or "run" or "follow" or "events")
            {
                continue;
            }

            options.Add("--" + option.Key);
            if (option.Key is not ("headless" or "json" or "alpha-scene-graph"))
            {
                options.Add(option.Key == "settings" ? Path.GetFullPath(option.Value!) : option.Value!);
            }
        }

        return new HostJob
        {
            Id = arguments.Get("job-id", null) ?? Guid.NewGuid().ToString("D"),
            Project = project,
            RunId = resume,
            Arguments = options
        };
    }
}
