using Echo.Models;

namespace Echo.Pipeline.Cloud;

public sealed class DenseCloudInputs
{
    public DenseCloudInputs(IReadOnlyList<string> depthUnits, string alignment, Settings settings,
        string computeImplementation)
    {
        DepthUnits = depthUnits;
        Alignment = alignment;
        ComputeBackend = settings.ComputeBackend;
        ComputeImplementation = computeImplementation;
        CloudNeighbours = settings.CloudNeighbours;
        CloudMinimumSupport = settings.CloudMinimumSupport;
        CloudDepthTolerance = settings.CloudDepthTolerance;
        CloudReprojectionTolerancePixels = settings.CloudReprojectionTolerancePixels;
        CloudMinimumParallaxDegrees = settings.CloudMinimumParallaxDegrees;
    }

    // Property order determines the serialized checkpoint key.
    public IReadOnlyList<string> DepthUnits
    {
        get;
    }
    public string Alignment
    {
        get;
    }
    public int CloudVersion => 9;
    public ComputeBackend ComputeBackend
    {
        get;
    }
    public string ComputeImplementation
    {
        get;
    }
    public int CloudNeighbours
    {
        get;
    }
    public int CloudMinimumSupport
    {
        get;
    }
    public double CloudDepthTolerance
    {
        get;
    }
    public double CloudReprojectionTolerancePixels
    {
        get;
    }
    public double CloudMinimumParallaxDegrees
    {
        get;
    }
}
