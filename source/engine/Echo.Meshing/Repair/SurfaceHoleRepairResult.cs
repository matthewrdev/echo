using System.Text.Json.Serialization;
using Echo.Models;

namespace Echo.Meshing.Repair;

public sealed record SurfaceHoleRepairResult(
    int RepairedHoles,
    int AddedFaces)
{
    [JsonIgnore]
    public Surface? InferredSurface
    {
        get; init;
    }
}
