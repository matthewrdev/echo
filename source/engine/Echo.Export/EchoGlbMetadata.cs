using Echo.Models;

namespace Echo.Export;

public sealed class EchoGlbMetadata
{
    public string Format { get; set; } = "echo-model-metadata";
    public int SchemaVersion { get; set; } = 1;
    public string CoordinateSpace { get; set; } = "model-local";
    public string Frame { get; set; } = "local";
    public string AxisConvention { get; set; } = "Y up; right-handed";
    public string Units { get; set; } = "unknown";
    public bool ScaleKnown
    {
        get; set;
    }
    public bool Georeferenced
    {
        get; set;
    }
    public GeoPosition? Origin
    {
        get; set;
    }
    public double[]? LocalToEcefRowMajor
    {
        get; set;
    }
    public string VerticalDatum { get; set; } = "unreferenced";
    public bool AbsoluteElevationKnown
    {
        get; set;
    }
    public EchoGlbProvenance Provenance { get; set; } = new();
    public EchoGlbQuality Quality { get; set; } = new();
    public List<string> Warnings { get; set; } = [];
}
