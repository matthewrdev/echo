namespace Echo.ImageProjection;

public interface IImageGeometryProjection
{
    IReadOnlyList<PointObservation> Observations(string project, string runId, double[] position, CancellationToken cancellation);
    ImageGeometryResult Project(ImageGeometryRequest request, CancellationToken cancellation);
}
