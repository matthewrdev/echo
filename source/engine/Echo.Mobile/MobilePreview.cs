using Echo.Models;

namespace Echo.Mobile;

public sealed record MobilePreview
{
    public MobilePreview StageSnapshot(string stage) => this with
    {
        CompletedStages = [.. CompletedStages, stage],
        Points = [],
        PointPhotos = null,
        PointConfidence = null,
        Quality = null
    };

    public MobileReuseReport Reuse { get; set; } = new();
    public string CreatedUtc { get; set; } = DateTime.UtcNow.ToString("O");
    public MobileProcessingSettings? ProcessingSettings
    {
        get; set;
    }
    public int Version { get; set; } = 1;
    public Echo.Models.QualityStatistics? Quality
    {
        get; set;
    }
    public int AlgorithmVersion { get; set; } = 8;
    public List<string> GpuOperations { get; set; } = [];
    public List<string> GpuDevices { get; set; } = [];
    public double GpuMilliseconds
    {
        get; set;
    }
    public List<ProcessingExecution> DepthExecutions { get; set; } = [];
    public string ProjectId { get; set; } = "";
    public string ProjectName { get; set; } = "";
    public string RunId { get; set; } = "";
    public Echo.Models.GeoPosition? Origin
    {
        get; set;
    }
    public string Frame { get; set; } = "";
    public bool Georeferenced
    {
        get; set;
    }
    public List<CameraPose> Cameras { get; set; } = [];
    public List<double[]> Points { get; set; } = [];
    public List<double?>? PointConfidence
    {
        get; set;
    }
    public List<string[]>? PointPhotos
    {
        get; set;
    }
    public List<MobilePreviewPhoto> Photos { get; set; } = [];
    public List<string> Warnings { get; set; } = [];
    public long ModelBytes
    {
        get; set;
    }
    public int TriangleCount
    {
        get; set;
    }
    public List<string> CompletedStages { get; set; } = ["features", "matching", "alignment"];
    public string? ModelSha256
    {
        get; set;
    }
}
