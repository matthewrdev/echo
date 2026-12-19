using System.Diagnostics;
using Echo.Models;

namespace Echo.Cli.Commands.Runtime;

public sealed class FieldCommand : ICliCommand
{
    public IReadOnlyCollection<string> Names => ["field"];

    public IReadOnlyList<CommandUsage> Usage =>
    [
        new("field check", "field check PHOTOS_DIRECTORY [REVIEW_JSON]", "Review capture quality and suggested viewpoints."),
        new("field video", "field video MOVIE OUTPUT_DIRECTORY", "Extract sharp, distinct frames for import."),
        new("field scan", "field scan FILE.echoscan OUTPUT_DIRECTORY", "Export a saved LiDAR mesh, photos and camera metadata."),
        new("field path", "field path CAPTURE_DIRECTORY", "Read the recorded camera path."),
        new("field notes", "field notes CAPTURE_DIRECTORY", "List capture notes."),
        new("field note", "field note CAPTURE_DIRECTORY TEXT [PHOTO]", "Append a field note.")
    ];

    public int Execute(Arguments arguments)
    {
        var path = Environment.GetEnvironmentVariable("ECHO_FIELD") ?? Path.Combine(AppContext.BaseDirectory, "EchoField");
        if (!File.Exists(path))
        {
            throw new EchoException("Use scripts/echo on Mac or set ECHO_FIELD to the EchoField executable.", 5);
        }

        if (arguments.Options.Count > 0 || !Usage.Any(item => item.Path == "field " + arguments.Word(1, "")))
        {
            throw new ArgumentException("Use echo field --help.");
        }

        var start = new ProcessStartInfo(path) { UseShellExecute = false };
        foreach (var word in arguments.Words.Skip(1))
        {
            start.ArgumentList.Add(word);
        }

        using var process = Process.Start(start) ?? throw new IOException("Cannot start EchoField.");
        process.WaitForExit();
        return process.ExitCode;
    }
}
