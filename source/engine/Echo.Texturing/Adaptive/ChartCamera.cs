using Echo.Geometry;
using Echo.Models;

namespace Echo.Texturing.Adaptive;

internal sealed class ChartCamera
{
    private readonly V3 centre;
    private readonly V3 right;
    private readonly V3 down;
    private readonly V3 forward;
    private readonly double focal;
    private readonly double scaleX;
    private readonly double scaleY;

    public ChartCamera(CameraPose camera, Photo photo)
    {
        centre = new V3(camera.Centre);
        right = new V3(camera.Rotation[0], camera.Rotation[3], camera.Rotation[6]);
        down = new V3(camera.Rotation[1], camera.Rotation[4], camera.Rotation[7]);
        forward = new V3(camera.Rotation[2], camera.Rotation[5], camera.Rotation[8]);
        focal = camera.FocalPixels;
        scaleX = 2 * focal / photo.Width;
        scaleY = 2 * focal / photo.Height;
        Width = Math.Max(1, (int)Math.Round(photo.Width / 8d, MidpointRounding.AwayFromZero));
        Height = Math.Max(1, (int)Math.Round(photo.Height / 8d, MidpointRounding.AwayFromZero));
    }

    public int Width
    {
        get;
    }
    public int Height
    {
        get;
    }

    public double Density(V3 point, V3 normal)
    {
        var offset = point - centre;
        var depth = offset.Dot(forward);
        var incidence = -normal.Dot(offset);
        return depth > 1e-6 && incidence > 0 ? focal * Math.Sqrt(incidence / (depth * depth * depth)) : 0;
    }

    // Depth buffers are only used to allocate texels. They never change the
    // photographs, visibility masks or projections used to paint those texels.
    public void Accumulate(ChartSurface surface, bool[] inferred, double[] support, float[] depth,
        V3[] projections, CancellationToken cancellation, bool subject = false)
    {
        Array.Clear(depth, 0, Width * Height);
        for (var face = 0; face < surface.Count; face++)
        {
            cancellation.ThrowIfCancellationRequested();
            var offset = surface.Centres[face] - centre;
            var z = offset.Dot(forward);
            if (z <= 0)
            {
                projections[face] = default;
                continue;
            }

            var x = offset.Dot(right) * scaleX / z;
            var y = offset.Dot(down) * scaleY / z;
            projections[face] = surface.Normals[face].Dot(offset) < 0 ? new V3(x, y, z) : default;
            if (Math.Abs(x) < 1.2 && Math.Abs(y) < 1.2)
            {
                var triangle = surface.Faces[face];
                Rasterize(Project(surface.Points[triangle.A]), Project(surface.Points[triangle.B]),
                    Project(surface.Points[triangle.C]), depth);
            }
        }

        for (var face = 0; face < projections.Length; face++)
        {
            var p = projections[face];
            var inFrame = Math.Abs(p.X) < 1 && Math.Abs(p.Y) < 1;
            var visible = p.Z > 0 && inFrame && !inferred[face];
            if (!visible)
            {
                continue;
            }

            var column = Math.Min(Width - 1, (int)((1 + p.X) * .5 * Width));
            var row = Math.Min(Height - 1, (int)((1 + p.Y) * .5 * Height));
            // Allow one percent depth error for oblique, downsampled triangles.
            if (depth[row * Width + column] * p.Z <= 1.01)
            {
                var centrality = Math.Exp(-1.6 * (p.X * p.X + p.Y * p.Y));
                if (subject)
                {
                    // Integrate effective projected pixels from each visible
                    // view, rather than multiplying by one winning camera.
                    var density = Density(surface.Centres[face], surface.Normals[face]);
                    support[face] += centrality * centrality * density * density;
                }
                else
                {
                    support[face] += centrality;
                }
            }
        }
    }

    private V3 Project(V3 point)
    {
        var offset = point - centre;
        var z = offset.Dot(forward);
        if (z <= 1e-4)
        {
            return default;
        }

        var inverse = 1 / z;
        return new V3(offset.Dot(right) * inverse * focal / 8 + (Width - 1) * .5,
            offset.Dot(down) * inverse * focal / 8 + (Height - 1) * .5, inverse);
    }

    private void Rasterize(V3 a, V3 b, V3 c, float[] depth)
    {
        var behind = a.Z <= 0 || b.Z <= 0 || c.Z <= 0;
        if (behind)
        {
            return;
        }

        var u = b - a;
        var v = c - a;
        var determinant = u.X * v.Y - v.X * u.Y;
        if (Math.Abs(determinant) < 1e-10)
        {
            return;
        }

        var x0 = Math.Max(0, Math.Ceiling(Math.Min(a.X, Math.Min(b.X, c.X))));
        var x1 = Math.Min(Width - 1, Math.Max(a.X, Math.Max(b.X, c.X)));
        var y0 = Math.Max(0, Math.Ceiling(Math.Min(a.Y, Math.Min(b.Y, c.Y))));
        var y1 = Math.Min(Height - 1, Math.Max(a.Y, Math.Max(b.Y, c.Y)));
        if (x0 > x1 || y0 > y1)
        {
            return;
        }

        for (var y = (int)y0; y <= y1; y++)
        {
            for (var x = (int)x0; x <= x1; x++)
            {
                var s = ((x - a.X) * v.Y - (y - a.Y) * v.X) / determinant;
                var t = ((y - a.Y) * u.X - (x - a.X) * u.Y) / determinant;
                var r = 1 - s - t;
                var inside = s >= 0 && t >= 0 && r >= 0;
                if (inside)
                {
                    var index = y * Width + x;
                    depth[index] = Math.Max(depth[index], (float)(r * a.Z + s * b.Z + t * c.Z));
                }
            }
        }
    }
}
