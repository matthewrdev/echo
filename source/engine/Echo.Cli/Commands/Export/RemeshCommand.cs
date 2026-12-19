using Echo.Models;
using Echo.Pipeline.Exporting;

namespace Echo.Cli.Commands.Export;

public sealed class RemeshCommand : ICliCommand
{
    private readonly IGlbRemesher remesher;
    private readonly ICommandOutput output;

    public RemeshCommand(IGlbRemesher remesher, ICommandOutput output)
    {
        this.remesher = remesher;
        this.output = output;
    }

    public IReadOnlyCollection<string> Names => ["remesh"];

    public IReadOnlyList<CommandUsage> Usage =>
    [
        new("remesh", "remesh FILE (--triangles N --texture-size PIXELS | --min-island-ratio R | --levels NAME:TRIANGLES:PIXELS[:BITS],...) --output NEW_PATH [--min-island-ratio R] [--rebake] [--compression none|draco] [--jpeg-quality 1..100]",
            "Simplify a static single-atlas GLB. Use a file for one level or a new directory for named levels. Use --rebake to simplify across UV seams and transfer colour to a new atlas.")
    ];

    private RemeshLevel[] ParseLevels(string value)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<RemeshLevel>();
        foreach (var item in value.Split(','))
        {
            var fields = item.Split(':');
            var name = fields[0];
            var validName = name.Length is > 0 and <= 64 && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
            if (!validName || !names.Add(name) || fields.Length is not (3 or 4))
            {
                throw new EchoException("Use unique NAME:TRIANGLES:PIXELS[:BITS] levels.", 2);
            }

            if (!int.TryParse(fields[1], out var triangles) || !int.TryParse(fields[2], out var pixels))
            {
                throw new EchoException("Expected integer triangle and texture budgets.", 2);
            }

            var precision = fields.Length == 4 ? fields[3] : "0";
            var exact = precision.StartsWith("exact", StringComparison.Ordinal);
            if (!int.TryParse(exact ? precision[5..] : precision, out var bits) || bits is < 0 or > 24)
            {
                throw new EchoException("Use 0–24 position bits, optionally prefixed by exact.", 2);
            }

            result.Add(new RemeshLevel(name, triangles, pixels, bits, exact));
        }

        return result.ToArray();
    }

    public int Execute(Arguments arguments)
    {
        var unknown = arguments.Options.Keys.Any(key => key is not ("triangles" or "texture-size"
            or "levels" or "min-island-ratio" or "rebake" or "output" or "compression" or "jpeg-quality" or "json"));
        if (arguments.Words.Count != 2 || unknown)
        {
            throw new EchoException("Use remesh FILE with a target and --output. See remesh --help.", 2);
        }

        var destination = arguments.Get("output", null) ?? throw new EchoException("--output is required.", 2);
        var batch = arguments.Options.ContainsKey("levels");
        var manual = arguments.Options.ContainsKey("triangles") || arguments.Options.ContainsKey("texture-size");
        if (batch && manual)
        {
            throw new EchoException("Choose --levels or a single triangle and texture budget.", 2);
        }

        var cleanupOnly = !manual && arguments.Options.ContainsKey("min-island-ratio");
        RemeshLevel[] levels = batch
            ? ParseLevels(arguments.Get("levels", "")!)
            : [new("custom", arguments.Int("triangles", cleanupOnly ? int.MaxValue : 0),
                arguments.Int("texture-size", cleanupOnly ? int.MaxValue : 0))];
        var compression = arguments.Get("compression", batch ? "draco" : "none");
        if (compression is not ("draco" or "none"))
        {
            throw new EchoException("Use --compression none or draco.", 2);
        }

        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler cancel = (_, e) =>
        {
            e.Cancel = true;
            cancellation.Cancel();
        };
        Console.CancelKeyPress += cancel;
        try
        {
            var rebake = arguments.Options.ContainsKey("rebake");
            var results = remesher.Run(arguments.RequiredWord(1), destination, levels, compression == "draco",
                arguments.Int("jpeg-quality", 90), cancellation.Token, rebake, directoryOutput: batch,
                minimumIslandRatio: arguments.Options.ContainsKey("min-island-ratio") ? arguments.Number("min-island-ratio") : null);
            var missed = results.Where(level => level.Triangles > level.TriangleBudget).Select(level => level.Uri).ToArray();
            output.Write(new
            {
                path = Path.GetFullPath(destination),
                levels = results,
                rebake,
                aboveBudget = missed,
                warning = missed.Length == 0 ? null : "Mesh constraints limited simplification."
            });
            return 0;
        }
        finally
        {
            Console.CancelKeyPress -= cancel;
        }
    }
}
