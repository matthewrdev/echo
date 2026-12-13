using System.Text.Json;
using Echo.Export;
using Echo.Imaging;
using Echo.Mobile;
using Echo.Models;

namespace Echo.Tests;

public sealed class MobileCoverageTests
{
    private readonly IRasterImageService images;
    private readonly IGlbWriter glb;

    public MobileCoverageTests(IRasterImageService images, IGlbWriter glb)
    {
        this.images = images;
        this.glb = glb;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Saved cloud confidence remains aligned with sampled points and fusion clears it", () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "echo-coverage-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var writer = new MobileStageWriter(images, glb);
                var preview = new MobilePreview { Points = [[1, 2, 3]], PointConfidence = [0.75] };
                var cloud = new DenseCloudData
                {
                    Samples =
                    [
                        new DenseSample(1, 2, 3, 0, 0, 0, 0, 0.25f),
                        new DenseSample(4, 5, 6, 0, 0, 0, 0, 0.875f),
                        new DenseSample(7, 8, 9, 0, 0, 0, 0, float.NaN)
                    ]
                };
                writer.Cloud(root, preview, cloud, default);
                using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "stages/cloud.json")));
                var values = json.RootElement.GetProperty("pointConfidence");
                if (values.GetArrayLength() != 3 || values[0].GetDouble() != 0.25
                    || values[1].GetDouble() != 0.875 || values[2].ValueKind != JsonValueKind.Null)
                {
                    throw new InvalidOperationException("Cloud confidence must preserve values and unknowns.");
                }

                writer.Fusion(root, preview, new FusedVolume { VoxelSize = 1, Samples = [new VolumeSample { X = 2, Y = 3, Z = 4 }] }, default);
                using var fusion = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "stages/fusion.json")));
                if (fusion.RootElement.TryGetProperty("pointConfidence", out var fusionConfidence)
                    && fusionConfidence.ValueKind != JsonValueKind.Null)
                {
                    throw new InvalidOperationException("Fusion must not inherit unrelated cloud confidence.");
                }

                if (preview.PointConfidence?.Single() != 0.75 || preview.Points.Single()[0] != 1)
                {
                    throw new InvalidOperationException("Writing fusion must restore the source preview.");
                }
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        });
    }
}
