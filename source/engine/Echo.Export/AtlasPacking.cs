using Echo.Models;
using SkiaSharp;

namespace Echo.Export;

internal static class AtlasPacking
{
    public static TexturedGlb Combine(List<AtlasPart> parts, int minimum)
    {
        if (parts.Count == 0)
        {
            throw new EchoException("No textured surfaces.", 2);
        }

        if (parts.Count == 1 && minimum == 0)
        {
            var part = parts[0];
            return new TexturedGlb(part.Mesh, part.Uvs, part.Image);
        }

        foreach (var part in parts)
        {
            using var info = SKCodec.Create(new MemoryStream(part.Image)) ?? throw new EchoException("Invalid atlas image.", 2);
            part.Width = info.Info.Width;
            part.Height = info.Info.Height;
        }

        const int padding = 2;
        var size = 16;
        parts = parts.OrderByDescending(p => p.Height).ThenByDescending(p => p.Width).ToList();
        while (size < minimum || !Pack(parts, size, padding))
        {
            if (size >= 16384)
            {
                throw new EchoException("Textures exceed the maximum 16384 pixel atlas.", 2);
            }

            size *= 2;
        }

        var mesh = new Surface();
        var uvs = new List<double[]>();
        using var bitmap = new SKBitmap(size, size);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        foreach (var part in parts)
        {
            using var image = SKBitmap.Decode(part.Image) ?? throw new EchoException("Invalid texture.", 2);
            using var shader = image.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp);
            using var paint = new SKPaint { Shader = shader };
            canvas.Save();
            canvas.Translate(part.X, part.Y);
            canvas.DrawRect(-padding, -padding, part.Width + 2 * padding, part.Height + 2 * padding, paint);
            canvas.Restore();
            var start = mesh.Vertices.Count;
            for (var i = 0; i < part.Mesh.Vertices.Count; i++)
            {
                var uv = part.Uvs[i];
                if (uv[0] is < -0.0001 or > 1.0001 || uv[1] is < -0.0001 or > 1.0001)
                {
                    throw new EchoException("Combining textures requires non-tiling UVs.", 2);
                }

                mesh.Vertices.Add(part.Mesh.Vertices[i]);
                uvs.Add([(part.X + uv[0] * part.Width) / size, (part.Y + uv[1] * part.Height) / size]);
            }

            foreach (var face in part.Mesh.Faces)
            {
                mesh.Faces.Add([start + face[0], start + face[1], start + face[2]]);
            }
        }

        canvas.Flush();
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return new TexturedGlb(mesh, uvs, png.ToArray());
    }

    private static bool Pack(List<AtlasPart> parts, int size, int padding)
    {
        var x = 0;
        var y = 0;
        var bottom = 0;
        foreach (var part in parts)
        {
            var width = part.Width + 2 * padding;
            if (x + width > size)
            {
                x = 0;
                y = bottom;
            }

            bottom = Math.Max(bottom, y + part.Height + 2 * padding);
            if (width > size || bottom > size)
            {
                return false;
            }

            part.X = x + padding;
            part.Y = y + padding;
            x += width;
        }

        return true;
    }
}
