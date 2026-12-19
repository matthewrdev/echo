namespace Echo.Pipeline.Exporting;

public interface IGlbRemesher
{
    IReadOnlyList<ModelLodOutput> Run(string input, string destination, IReadOnlyList<RemeshLevel> levels,
        bool draco, int quality, CancellationToken cancellation, bool rebake = false, bool directoryOutput = false,
        double? minimumIslandRatio = null);
}
