using System.Text.Json;
using Echo.Imaging;
using Echo.Export;
using Echo.Models;
using SkiaSharp;

namespace Echo.Mobile;

public sealed class MobileStageWriter
{
    private readonly IRasterImageService images;
    private readonly IGlbWriter exporter;

    public MobileStageWriter(IRasterImageService images, IGlbWriter exporter)
    {
        this.images = images;
        this.exporter = exporter;
    }

    public void Features(string directory, List<FeatureSet> features, CancellationToken cancellation, Action<MobileJobStatus> progress)
    {
        var path = Directory.CreateDirectory(Path.Combine(directory, "stages", "features")).FullName;
        using var paint = new SKPaint { Color = SKColors.Cyan, StrokeWidth = 1.5f, Style = SKPaintStyle.Stroke, IsAntialias = true };
        for (var index = 0; index < features.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            progress(new MobileJobStatus("running", "Saving feature previews", index, features.Count, "features", "photos"));
            var set = features[index];
            using var bitmap = images.Decode(Path.Combine(directory, set.ImageId + ".jpg"));
            using var canvas = new SKCanvas(bitmap);
            foreach (var feature in set.Features)
            {
                canvas.DrawCircle((float)feature.X, (float)feature.Y, 3, paint);
            }

            images.Save(bitmap, Path.Combine(path, set.ImageId + ".jpg"), SKEncodedImageFormat.Jpeg);
        }
    }

    public void Matches(MobileAlignmentRequest request, List<ImagePair> pairs, CancellationToken cancellation, Action<MobileJobStatus> progress)
    {
        var path = Directory.CreateDirectory(Path.Combine(request.InputDirectory, "stages", "matching")).FullName;
        var photos = request.Photos.ToDictionary(photo => photo.Id);
        for (var index = 0; index < pairs.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            progress(new MobileJobStatus("running", "Saving matches", index, pairs.Count, "alignment", "pairs"));
            var pair = pairs[index];
            var a = photos[pair.A];
            var b = photos[pair.B];
            var inspection = new MobileMatchInspection
            {
                A = pair.A,
                B = pair.B,
                WidthA = a.Width,
                WidthB = b.Width,
                Height = Math.Max(a.Height, b.Height),
                Total = pair.Matches.Count,
                Matches = pair.Matches.Take(2000).ToList()
            };
            File.WriteAllText(Path.Combine(path, pair.A + "-" + pair.B + ".json"),
                JsonSerializer.Serialize(inspection, MobileJsonContext.Default.MobileMatchInspection));
        }
    }

    public void Texture(string directory, Echo.Texturing.TextureResult texture)
    {
        using var output = File.Create(Path.Combine(directory, "stages", "texture.json"));
        JsonSerializer.Serialize(output, texture, MobileJsonContext.Default.TextureResult);
    }

    public void Mesh(string directory, Surface mesh)
    {
        using var bitmap = new SKBitmap(1, 1);
        bitmap.Erase(SKColors.LightGray);
        using var texture = bitmap.Encode(SKEncodedImageFormat.Jpeg, 90);
        var uvs = mesh.Vertices.Select(_ => new double[] { 0, 0 }).ToList();
        exporter.Write(Path.Combine(directory, "stages", "mesh.glb"), mesh, uvs, texture.ToArray());
    }

    public void Fusion(string directory, MobilePreview preview, FusedVolume volume, CancellationToken cancellation)
    {
        var snapshot = preview.StageSnapshot("fusion");
        var count = Math.Min(20000, volume.Samples.Count);
        for (var i = 0; i < count; i++)
        {
            var sample = volume.Samples[(int)((long)i * volume.Samples.Count / count)];
            snapshot.Points.Add([sample.X * volume.VoxelSize, sample.Y * volume.VoxelSize, sample.Z * volume.VoxelSize]);
        }

        Review(directory, snapshot, cancellation);
    }

    private void Review(string directory, MobilePreview preview, CancellationToken cancellation)
    {
        var name = preview.CompletedStages[^1];
        cancellation.ThrowIfCancellationRequested();
        var path = Directory.CreateDirectory(Path.Combine(directory, "stages")).FullName;
        using var output = File.Create(Path.Combine(path, name + ".json"));
        JsonSerializer.Serialize(output, preview, MobileJsonContext.Default.MobilePreview);
    }

    public void Depth(string directory, DepthMap map, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var path = Directory.CreateDirectory(Path.Combine(directory, "stages", "depth")).FullName;
        var valid = Enumerable.Range(0, map.SampleCount).Select(map.DepthAt).Where(value => float.IsFinite(value) && value > 0).Order().ToArray();
        var near = valid.Length == 0 ? 0 : valid[(int)(valid.Length * 0.02)];
        var far = valid.Length == 0 ? 1 : valid[Math.Min(valid.Length - 1, (int)(valid.Length * 0.98))];
        var summary = new MobileDepthSummary(map.Width, map.Height, valid.Length, map.SampleCount, near, far);
        File.WriteAllText(Path.Combine(path, map.ImageId + ".json"), JsonSerializer.Serialize(summary, MobileJsonContext.Default.MobileDepthSummary));
        var range = Math.Max(1e-6f, far - near);
        using var bitmap = new SKBitmap(map.Width, map.Height);
        var colors = new SKColor[map.Width * map.Height];
        for (var i = 0; i < colors.Length; i++)
        {
            var depth = map.DepthAt(i);
            var value = (byte)Math.Clamp((depth - near) / range * 255, 0, 255);
            colors[i] = float.IsFinite(depth) && depth > 0 ? new SKColor(value, (byte)(255 - value), 180) : SKColors.Black;
        }

        bitmap.Pixels = colors;
        images.Save(bitmap, Path.Combine(path, map.ImageId + ".png"), SKEncodedImageFormat.Png);
    }

    public void Cloud(string directory, MobilePreview alignment, DenseCloudData cloud, CancellationToken cancellation)
    {
        var preview = alignment.StageSnapshot("cloud");
        preview.PointConfidence = [];
        var count = Math.Min(20000, cloud.Samples.Count);
        for (var i = 0; i < count; i++)
        {
            var point = cloud.Samples[(int)((long)i * cloud.Samples.Count / count)];
            preview.Points.Add([point.X, point.Y, point.Z]);
            preview.PointConfidence.Add(float.IsFinite(point.Confidence) && point.Confidence >= 0 && point.Confidence <= 1
                ? point.Confidence : null);
        }

        Review(directory, preview, cancellation);
    }
}
