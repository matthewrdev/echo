using Echo.Geometry;
using Echo.Models;
using Echo.Meshing.Geometry;
using Echo.Texturing.Charts;

namespace Echo.Texturing.Rasterization;

internal readonly struct RestorationTriangle
{
    private readonly V3 a;
    private readonly V3 b;
    private readonly V3 c;
    private readonly TextureCoordinate u;
    private readonly TextureCoordinate v;
    private readonly TextureCoordinate w;
    private readonly double determinant;

    public RestorationTriangle(SurfaceGeometryReader geometry, TextureResult texture, int index)
    {
        var face = geometry.Face(index);
        a = geometry.Vertex(face[0]);
        b = geometry.Vertex(face[1]);
        c = geometry.Vertex(face[2]);
        var uv = texture.Uvs[face[0]];
        u = new TextureCoordinate(uv[0] * texture.Size, uv[1] * texture.Size);
        var vv = texture.Uvs[face[1]];
        v = new TextureCoordinate(vv[0] * texture.Size, vv[1] * texture.Size);
        var wv = texture.Uvs[face[2]];
        w = new TextureCoordinate(wv[0] * texture.Size, wv[1] * texture.Size);
        determinant = (v.Y - w.Y) * (u.X - w.X) + (w.X - v.X) * (u.Y - w.Y);
        Left = Math.Clamp((int)Math.Floor(Math.Min(u.X, Math.Min(v.X, w.X))), 0, texture.Size - 1);
        Right = Math.Clamp((int)Math.Ceiling(Math.Max(u.X, Math.Max(v.X, w.X))), 0, texture.Size - 1);
        Top = Math.Clamp((int)Math.Floor(Math.Min(u.Y, Math.Min(v.Y, w.Y))), 0, texture.Size - 1);
        Bottom = Math.Clamp((int)Math.Ceiling(Math.Max(u.Y, Math.Max(v.Y, w.Y))), 0, texture.Size - 1);
        Normal = (b - a).Cross(c - a).Unit;
    }

    public int Left
    {
        get;
    }
    public int Right
    {
        get;
    }
    public int Top
    {
        get;
    }
    public int Bottom
    {
        get;
    }
    public V3 Normal
    {
        get;
    }
    public bool TryPoint(double x, double y, out V3 point)
    {
        point = default;
        if (Math.Abs(determinant) < 1e-10)
        {
            return false;
        }

        var first = ((v.Y - w.Y) * (x - w.X) + (w.X - v.X) * (y - w.Y)) / determinant;
        var second = ((w.Y - u.Y) * (x - w.X) + (u.X - w.X) * (y - w.Y)) / determinant;
        var third = 1 - first - second;
        var inside = first >= -1e-7 && second >= -1e-7 && third >= -1e-7;
        if (!inside)
        {
            return false;
        }

        point = a * first + b * second + c * third;
        return true;
    }
}
