using Echo.Models;

namespace Echo.Mobile;

public sealed class MobilePhotoSubsetRequest
{
    public List<string> Paths { get; set; } = [];
    public PhotoTrimmingOptions Options { get; set; } = new();
}
