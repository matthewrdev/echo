using Echo.ImageProjection;

namespace Echo.Cli.Commands.ImageProjection;

internal sealed class PointPhotosCommand : ICliCommand
{
    private readonly IImageGeometryProjection projection;
    private readonly ICommandOutput output;

    public PointPhotosCommand(IImageGeometryProjection projection, ICommandOutput output)
    {
        this.projection = projection;
        this.output = output;
    }

    public IReadOnlyCollection<string> Names => ["point-photos"];

    public IReadOnlyList<CommandUsage> Usage =>
    [
        new("point-photos", "--project PATH point-photos --x X --y Y --z Z [--tolerance DISTANCE] [--run RUN_ID]",
            "Find calibrated source pixels and distances to the first mesh hit. A tolerance filters occluded or missed points.")
    ];

    public int Execute(Arguments args)
    {
        if (args.Words.Count != 1 || args.Options.Keys.Any(key => key is not ("project" or "run" or "x" or "y" or "z" or "tolerance")))
        {
            throw new ArgumentException("Use point-photos --help.");
        }

        var project = args.Get("project", null) ?? throw new ArgumentException("Missing --project.");
        var limit = args.Options.ContainsKey("tolerance") ? args.Number("tolerance") : (double?)null;
        if (limit.HasValue && (limit < 0 || !double.IsFinite(limit.Value)))
        {
            throw new ArgumentException("Use a finite non-negative tolerance.");
        }

        var photos = projection.Observations(project, args.Get("run", "latest")!,
            [args.Number("x"), args.Number("y"), args.Number("z")], CancellationToken.None);
        output.Write(photos.Where(photo => !limit.HasValue || photo.SurfaceDistance <= limit).ToList());
        return 0;
    }
}
