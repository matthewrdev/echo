using System.Security.Cryptography;
using System.Text.Json;
using Echo.Mobile;
using SkiaSharp;

namespace Echo.Tests;

public sealed class MobileAlignmentFixture
{
    public MobileAlignmentRequest Create(string directory)
    {
        Directory.CreateDirectory(directory);
        var request = new MobileAlignmentRequest
        {
            CaptureId = Guid.NewGuid().ToString(),
            Name = "Native alignment validation",
            InputDirectory = directory,
            OutputPath = Path.Combine(directory, "review.json")
        };
        var random = new Random(731);
        var texture = new byte[1024 * 1024];
        random.NextBytes(texture);
        const int width = 640;
        const int height = 480;
        const double focal = width * .8660254;
        for (var view = 0; view < 5; view++)
        {
            var pixels = new byte[width * height];
            using var bitmap = new SKBitmap(width, height);
            var cameraX = (view - 2) * .2;
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var rayX = (x - width / 2.0) / focal;
                    var rayY = (y - height / 2.0) / focal;
                    var depth = cameraX + rayX * 4 < 0 ? 4 : 8;
                    var worldX = cameraX + rayX * depth;
                    var worldY = rayY * depth;
                    var value = Sample(texture, worldX * 24 + 512, worldY * 24 + 512);
                    pixels[y * width + x] = value;
                    bitmap.SetPixel(x, y, new SKColor(value, value, value));
                }
            }

            using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            var bytes = encoded.ToArray();
            var id = Convert.ToHexStringLower(SHA256.HashData(bytes));
            var name = $"view-{view:00}.png";
            File.WriteAllBytes(Path.Combine(directory, name), bytes);
            File.WriteAllBytes(Path.Combine(directory, id + ".gray"), pixels);
            using var colour = bitmap.Encode(SKEncodedImageFormat.Jpeg, 90);
            File.WriteAllBytes(Path.Combine(directory, id + ".jpg"), colour.ToArray());
            request.Photos.Add(new MobilePhotoInput { Id = id, Name = name, Width = width, Height = height, FocalPixels = focal });
        }

        File.WriteAllText(Path.Combine(directory, "request.json"), JsonSerializer.Serialize(request, MobileJsonContext.Default.MobileAlignmentRequest));
        return request;
    }

    private byte Sample(byte[] texture, double x, double y)
    {
        var left = (int)Math.Floor(x);
        var top = (int)Math.Floor(y);
        var dx = x - left;
        var dy = y - top;
        var first = texture[top * 1024 + left] * (1 - dx) + texture[top * 1024 + left + 1] * dx;
        var second = texture[(top + 1) * 1024 + left] * (1 - dx) + texture[(top + 1) * 1024 + left + 1] * dx;
        return (byte)(first * (1 - dy) + second * dy);
    }
}
