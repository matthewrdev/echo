using Echo.Geometry;
using Echo.Models;

namespace Echo.Texturing.Rasterization;

public sealed class RestorationPhoto
{
    public RestorationPhoto(Photo photo, CameraPose camera)
    {
        Photo = photo;
        Centre = new V3(camera.Centre);
        Projector = new CameraProjector(photo, camera);
        Focal = CameraGeometry.Focal(photo, camera);
    }

    public Photo Photo
    {
        get;
    }
    public V3 Centre
    {
        get;
    }
    public CameraProjector Projector
    {
        get;
    }
    public double Focal
    {
        get;
    }

    public double Score(V3 point, V3 normal)
    {
        var projected = Projector.Project(point);
        if (!Inside(projected))
        {
            return 0;
        }

        var direction = Centre - point;
        var facing = Math.Abs(normal.Dot(direction.Unit));
        return facing < .2 ? 0 : facing * Focal * Focal / (direction.Dot(direction) + 1e-12);
    }

    public bool Inside(V3? projected)
    {
        if (projected is not V3 point)
        {
            return false;
        }

        var insideX = point.X >= 1 && point.X < Photo.Width - 2;
        var insideY = point.Y >= 1 && point.Y < Photo.Height - 2;
        return insideX && insideY;
    }
}
