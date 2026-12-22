using Echo.Geometry;
using Echo.Models;

namespace Echo.Depth;

internal sealed class SubjectCamera
{
    private readonly CameraProjector projector;
    private readonly Photo photo;
    private readonly CameraPose pose;

    public SubjectCamera(Photo photo, CameraPose pose)
    {
        this.photo = photo;
        this.pose = pose;
        Centre = new V3(pose.Centre);
        projector = new CameraProjector(photo, pose);
    }

    public V3 Centre
    {
        get;
    }

    public DepthView View(DepthMap map) => new(photo, pose, map);

    public bool InFrame(V3 point)
    {
        if (projector.Project(point) is not { } pixel)
        {
            return false;
        }

        var horizontal = pixel.X >= 0 && pixel.X < photo.Width;
        var vertical = pixel.Y >= 0 && pixel.Y < photo.Height;
        return horizontal && vertical;
    }
}
