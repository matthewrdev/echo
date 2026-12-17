using Echo.Geometry;
using Echo.Models;

namespace Echo.Optimization;

/// <summary>Camera values shared by all observations of a single linearisation.</summary>
internal readonly struct PreparedBundleCamera
{
    public PreparedBundleCamera(Photo photo, CameraPose camera)
    {
        var rotation = camera.Rotation;
        XAxis = new V3(rotation[0], rotation[1], rotation[2]);
        YAxis = new V3(rotation[3], rotation[4], rotation[5]);
        ZAxis = new V3(rotation[6], rotation[7], rotation[8]);
        Centre = new V3(camera.Centre);
        Focal = CameraGeometry.Focal(photo, camera);
        HalfWidth = photo.Width * .5;
        HalfHeight = photo.Height * .5;
        Scale = 1000.0 / photo.Width;
    }

    public V3 XAxis
    {
        get;
    }
    public V3 YAxis
    {
        get;
    }
    public V3 ZAxis
    {
        get;
    }
    public V3 Centre
    {
        get;
    }
    public double Focal
    {
        get;
    }
    public double HalfWidth
    {
        get;
    }
    public double HalfHeight
    {
        get;
    }
    public double Scale
    {
        get;
    }

    public V3 Transform(V3 point)
    {
        var delta = point - Centre;
        return new V3(
            XAxis.X * delta.X + YAxis.X * delta.Y + ZAxis.X * delta.Z,
            XAxis.Y * delta.X + YAxis.Y * delta.Y + ZAxis.Y * delta.Z,
            XAxis.Z * delta.X + YAxis.Z * delta.Y + ZAxis.Z * delta.Z);
    }
}
