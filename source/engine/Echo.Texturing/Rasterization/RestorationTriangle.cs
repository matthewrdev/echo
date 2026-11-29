using Echo.Geometry;
using Echo.Models;

namespace Echo.Texturing.Rasterization;

internal sealed class RestorationTriangle
{
    private readonly V3 a;
    private readonly V3 b;
    private readonly V3 c;
    private readonly double[] u;
    private readonly double[] v;
    private readonly double[] w;
    private readonly double determinant;

    public RestorationTriangle(Surface mesh, TextureResult texture, int index)
    {
        var face = mesh.Faces[index];
        a = new V3(mesh.Vertices[face[0]]);
        b = new V3(mesh.Vertices[face[1]]);
        c = new V3(mesh.Vertices[face[2]]);
        u = texture.Uvs[face[0]].Select(value => value * texture.Size).ToArray();
        v = texture.Uvs[face[1]].Select(value => value * texture.Size).ToArray();
        w = texture.Uvs[face[2]].Select(value => value * texture.Size).ToArray();
        determinant = (v[1] - w[1]) * (u[0] - w[0]) + (w[0] - v[0]) * (u[1] - w[1]);
        Left = Math.Clamp((int)Math.Floor(Math.Min(u[0], Math.Min(v[0], w[0]))), 0, texture.Size - 1);
        Right = Math.Clamp((int)Math.Ceiling(Math.Max(u[0], Math.Max(v[0], w[0]))), 0, texture.Size - 1);
        Top = Math.Clamp((int)Math.Floor(Math.Min(u[1], Math.Min(v[1], w[1]))), 0, texture.Size - 1);
        Bottom = Math.Clamp((int)Math.Ceiling(Math.Max(u[1], Math.Max(v[1], w[1]))), 0, texture.Size - 1);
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

        var first = ((v[1] - w[1]) * (x - w[0]) + (w[0] - v[0]) * (y - w[1])) / determinant;
        var second = ((w[1] - u[1]) * (x - w[0]) + (u[0] - w[0]) * (y - w[1])) / determinant;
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
