using Echo.Handoff;
using Echo.Infrastructure;
using Echo.Models;
using Echo.Projects;

namespace Echo.Cli.Commands.Projects;

public sealed class QualityReportCommand : ICliCommand
{
    private readonly IReconstructionReviewBuilder reviews;
    private readonly IProjectStoreFactory stores;
    private readonly ICommandOutput output;

    public QualityReportCommand(IProjectStoreFactory stores, ICommandOutput output, IReconstructionReviewBuilder reviews)
    {
        this.reviews = reviews;
        this.stores = stores;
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
        store.Load();
        var run = store.GetRun(args.Get("run", "latest")!);
        output.Write(reviews.Build(store, run, path => path, mobile: false));
        return 0;
    }
}
