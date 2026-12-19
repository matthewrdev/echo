using System.Numerics;
using Echo.Export;
using SkiaSharp;

namespace Echo.Assets;

/// <summary>Two-sided CPU rasterizer for inspecting a framed static model. Triangles crossing the eye plane are excluded.</summary>
internal static class SurfacePreview
{
    public static byte[] Render(TexturedGlb model, SKBitmap atlas, Matrix4x4 camera, int width, int height)
    {
        if (width is < 1 or > 4096 || height is < 1 or > 4096)
        {
            throw new ArgumentOutOfRangeException(nameof(width));
        }

        var pixels = new byte[width * height * 4];
        var depth = new float[width * height];
        Array.Fill(depth, float.PositiveInfinity);
        var vertices = new Vector4[model.Mesh.Vertices.Count];
        for (var i = 0; i < vertices.Length; i++)
        {
            var v = model.Mesh.Vertices[i];
            var clip = Vector4.Transform(new Vector4((float)v[0], (float)v[1], (float)v[2], 1), camera);
            if (clip.W > 0)
            {
                var ndc = clip / clip.W;
                vertices[i] = new Vector4((1 + ndc.X) * width / 2, (1 - ndc.Y) * height / 2, ndc.Z, 1 / clip.W);
            }
        }

        foreach (var face in model.Mesh.Faces)
        {
            var a = vertices[face[0]];
            var b = vertices[face[1]];
            var c = vertices[face[2]];
            if (Math.Min(a.W, Math.Min(b.W, c.W)) <= 0)
            {
                continue;
            }

            var ab = b - a;
            var ac = c - a;
            var det = ab.X * ac.Y - ab.Y * ac.X;
            if (Math.Abs(det) < 1e-9f)
            {
                continue;
            }

            var min = Vector4.Min(a, Vector4.Min(b, c));
            var max = Vector4.Max(a, Vector4.Max(b, c));
            var uvA = Uv(model, face[0]) * a.W;
            var uvB = Uv(model, face[1]) * b.W;
            var uvC = Uv(model, face[2]) * c.W;
            for (var y = Math.Max(0, (int)min.Y); y < height && y <= max.Y; y++)
            {
                for (var x = Math.Max(0, (int)min.X); x < width && x <= max.X; x++)
                {
                    var dx = x + .5f - a.X;
                    var dy = y + .5f - a.Y;
                    var v = (dx * ac.Y - dy * ac.X) / det;
                    var w = (dy * ab.X - dx * ab.Y) / det;
                    var u = 1 - v - w;
                    if (Math.Min(u, Math.Min(v, w)) < -1e-5f)
                    {
                        continue;
                    }

                    var z = a.Z * u + b.Z * v + c.Z * w;
                    var index = y * width + x;
                    if (z is < 0 or > 1 || z >= depth[index])
                    {
                        continue;
                    }

                    var uv = (uvA * u + uvB * v + uvC * w) / (a.W * u + b.W * v + c.W * w);
                    var tx = Math.Clamp((int)(uv.X * atlas.Width), 0, atlas.Width - 1);
                    var ty = Math.Clamp((int)(uv.Y * atlas.Height), 0, atlas.Height - 1);
                    var colour = atlas.GetPixel(tx, ty);
                    depth[index] = z;
                    pixels[index * 4] = colour.Red;
                    pixels[index * 4 + 1] = colour.Green;
                    pixels[index * 4 + 2] = colour.Blue;
                    pixels[index * 4 + 3] = colour.Alpha;
                }
            }
        }

        return pixels;
    }

    private static Vector2 Uv(TexturedGlb model, int index)
    {
        var uv = model.Uvs[index];
        return new Vector2((float)uv[0], (float)uv[1]);
    }
}
