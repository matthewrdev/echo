using System.Text.Json.Serialization;

namespace Echo.Mobile;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(MobileAlignmentRequest))]
[JsonSerializable(typeof(MobileAlignmentCheckpoint))]
[JsonSerializable(typeof(Echo.Models.ReconstructionScene))]
[JsonSerializable(typeof(MobileJobStatus))]
[JsonSerializable(typeof(MobilePreview))]
[JsonSerializable(typeof(MobileDepthSummary))]
[JsonSerializable(typeof(MobileMatchInspection))]
[JsonSerializable(typeof(Echo.Texturing.TextureResult))]
[JsonSerializable(typeof(MobileGuidanceResult))]
[JsonSerializable(typeof(MobilePhotoSubsetRequest))]
[JsonSerializable(typeof(MobilePhotoSubsetResult))]
public partial class MobileJsonContext : JsonSerializerContext
{
}
