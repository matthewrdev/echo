using Echo.Models;

namespace Echo.Optimization;

internal sealed class BundleCostEvaluator
{
    private readonly int[] offsets;
    private readonly double[] residuals;
    private readonly ParallelOptions options;
    private readonly List<Track> tracks;
    private readonly List<CameraPose> cameras;
    private readonly BundleCameraConstraints constraints;
    private readonly BundleParameterLayout layout;

    public BundleCostEvaluator(List<Track> tracks, List<CameraPose> cameras, BundleCameraConstraints constraints,
        BundleParameterLayout layout, ParallelOptions options, int[] offsets, double[] residuals)
    {
        this.tracks = tracks;
        this.cameras = cameras;
        this.constraints = constraints;
        this.layout = layout;
        this.options = options;
        this.offsets = offsets;
        this.residuals = residuals;
    }

    public double Evaluate(RadialLens lens)
    {
        // Compute independent losses in parallel. The reduction order governs step acceptance.
        BundleResiduals.EvaluateLosses(tracks, constraints.Photos, cameras, lens, offsets, residuals, options);
        double cost = 0;
        foreach (var contribution in residuals)
        {
            cost += contribution;
        }

        return constraints.AddCost(cost, layout);
    }
}
