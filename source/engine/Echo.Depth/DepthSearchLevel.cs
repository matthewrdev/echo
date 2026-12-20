using Echo.Geometry;
using Echo.Imaging;
using Echo.Models;

namespace Echo.Depth;

// Shared by all workers for one image level. Each worker owns its scratch
// buffers and writes only the rows it was assigned in Result.
internal sealed record DepthSearchLevel(
    GrayscaleImage Reference,
    CameraPose Camera,
    V3 Centre,
    double Focal,
    int PatchSpacing,
    StereoView[] Views,
    DepthSearchRange Range,
    double[] PlaneDepths,
    DepthMap? Prior,
    bool[]? SkyMask,
    DepthMap Result)
{
    public const int RowStep = 2;

    public int Margin => 2 * PatchSpacing + 1;
}
