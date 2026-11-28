using Echo.Models;

namespace Echo.Mobile;

public sealed class MobileGuidanceReference
{
    public FeatureSet Features { get; init; } = new();
    public Photo Photo { get; init; } = new();
}
