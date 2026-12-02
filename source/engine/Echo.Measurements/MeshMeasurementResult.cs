namespace Echo.Measurements;

public sealed record MeshMeasurementResult
{
    public string? RunId
    {
        get; init;
    }
    public string LengthUnit { get; init; } = "model units";
    public string SurfaceKind { get; init; } = "model";
    public string? SourceArtifact
    {
        get; init;
    }
    public int Faces
    {
        get; init;
    }
    public int Components
    {
        get; init;
    }
    public int BoundaryEdges
    {
        get; init;
    }
    public int NonManifoldEdges
    {
        get; init;
    }
    public int WindingConflicts
    {
        get; init;
    }
    public int DegenerateFaces
    {
        get; init;
    }
    public double SurfaceArea
    {
        get; init;
    }
    public double? EnclosedVolume
    {
        get; init;
    }
    public bool Closed
    {
        get
        {
            var validTopology = NonManifoldEdges == 0 && WindingConflicts == 0 && DegenerateFaces == 0;
            return Faces > 0 && BoundaryEdges == 0 && validTopology;
        }
    }
    public string VolumeDefinition { get; init; } = "Sum of enclosed shell volumes. Assumes shells do not self-intersect or overlap; nested shells are counted separately.";
}
