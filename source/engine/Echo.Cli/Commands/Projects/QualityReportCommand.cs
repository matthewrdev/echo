using Echo.Handoff;
using Echo.Infrastructure;
using Echo.Models;
using Echo.Pipeline.Runs;
using Echo.Projects;

namespace Echo.Cli.Commands.Projects;

public sealed class QualityReportCommand : ICliCommand
{
    private readonly IReconstructionReviewBuilder reviews;
    private readonly IProjectStoreFactory stores;
    private readonly IProjectInspector inspector;
    private readonly ICommandOutput output;

    public QualityReportCommand(IProjectStoreFactory stores, IProjectInspector inspector, ICommandOutput output, IReconstructionReviewBuilder reviews)
    {
        this.reviews = reviews;
        this.stores = stores;
        this.inspector = inspector;
        this.output = output;
    }

    public IReadOnlyCollection<string> Names => ["quality-report"];
    public IReadOnlyList<CommandUsage> Usage =>
    [
        new("quality-report", "--project PATH quality-report [--run RUN_ID]", "Read quality statistics for one saved reconstruction.")
    ];

    public int Execute(Arguments args)
    {
        var store = stores.Open(args.Get("project", null) ?? throw new EchoException("--project PATH is required.", 2));
        var inspection = inspector.Inspect(store, args.Get("run", "latest")!);
        var run = inspection.Run ?? throw new EchoException("Choose a saved processing run.", 2);
        var scene = inspection.Reconstruction ?? new ReconstructionScene();
        var result = reviews.Build(store, run, scene, path => path);
        result.Warnings.AddRange(inspection.Warnings);
        if (scene.Cameras.Count > ReconstructionReviewBuilder.MaximumCameras)
        {
            result.Warnings.Add("Camera diagram is limited to 2,000 cameras; statistics include all cameras.");
        }

        output.Write(result);
        return 0;
    }
}
