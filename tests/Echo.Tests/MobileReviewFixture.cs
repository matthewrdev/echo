using Echo.Export;
using Echo.Infrastructure;
using Echo.Models;
using Echo.Projects;
using SkiaSharp;

namespace Echo.Tests;

public sealed class MobileReviewFixture
{
    private readonly IProjectStoreFactory stores;
    private readonly IFileOperations files;
    private readonly IGlbWriter glb;

    public MobileReviewFixture(IProjectStoreFactory stores, IFileOperations files, IGlbWriter glb)
    {
        this.stores = stores;
        this.files = files;
        this.glb = glb;
    }

    internal void SaveConnectedAlignment(string root, RunData run)
    {
        var cameras = run.Snapshot.Images.Select(image => new CameraPose { ImageId = image.Id, FocalPixels = 640 }).ToList();
        var filler = new CloudPoint { Position = [0, 0, 10] };
        var link = new CloudPoint { Position = [0, 0, 10], ImageA = cameras[0].ImageId, ImageB = cameras[1].ImageId };
        var scene = new ReconstructionScene
        {
            Cameras = cameras,
            Points = Enumerable.Repeat(filler, 1_000_000).Append(link).ToList()
        };
        var store = stores.Open(root);
        run.Artifacts["alignment"] = "artifacts/alignment/connected";
        files.AtomicData(store.PathFor(run.Artifacts["alignment"] + "/scene.json"), scene);
        store.SaveRun(run);
    }

    public RunData Create(string root)
    {
        var store = stores.Open(root);
        store.Init("Mobile review fixture");
        using var bitmap = new SKBitmap(64, 64);
        bitmap.Erase(SKColors.Coral);
        using var encoded = bitmap.Encode(SKEncodedImageFormat.Jpeg, 90);
        var imagePath = store.PathFor("fixture.jpg");
        File.WriteAllBytes(imagePath, encoded.ToArray());
        store.Import([new PhotoImportEntry(imagePath, "Review fixture")]);
        var snapshot = store.Load();
        var placed = snapshot.Images[0];
        snapshot.Images.Add(new Photo
        {
            Id = "unplaced-photo",
            Name = "Unregistered photograph",
            Hash = placed.Hash,
            Preview = placed.Preview
        });
        var run = new RunData
        {
            Id = "aabbccddeeff00112233445566778899",
            Target = "export",
            Status = "completed",
            Snapshot = snapshot,
            Artifacts = new Dictionary<string, string>
            {
                ["alignment"] = "artifacts/alignment/mobile",
                ["export"] = "artifacts/export/mobile"
            }
        };
        var scene = new ReconstructionScene
        {
            Cameras =
            [
                new CameraPose { ImageId = placed.Id, FocalPixels = 640, Centre = [0, 0, -2] }
            ],
            Points = Enumerable.Range(0, 25000).Select(index => new CloudPoint
            {
                Position = [Math.Cos(index * 0.1), (index % 100) / 50.0 - 1, Math.Sin(index * 0.1)]
            }).ToList(),
            Unplaced = ["unplaced-photo"]
        };
        files.AtomicData(store.PathFor("artifacts/alignment/mobile/scene.json"), scene);
        var surface = new Surface
        {
            Vertices = [[-1, -1, 0], [1, -1, 0], [1, 1, 0], [-1, 1, 0], [0, 0, 1]],
            Faces = [[0, 1, 4], [1, 2, 4], [2, 3, 4], [3, 0, 4], [0, 3, 2], [0, 2, 1]]
        };
        glb.Write(store.PathFor("artifacts/export/mobile/cliff.glb"), surface,
            [[0, 0], [1, 0], [1, 1], [0, 1], [0.5, 0.5]], encoded.ToArray());
        store.SaveRun(run);
        return run;
    }
}
