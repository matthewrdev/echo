using Echo.Meshing.Repair;
using Echo.Models;

namespace Echo.Tests;

internal sealed class VegetationHoleRepairFixture
{
    public ProjectData Project { get; } = new();
    public ReconstructionScene Scene { get; } = new();
    public List<DepthMap> Maps { get; } = [];
    public Dictionary<string, SemanticMap> Semantics { get; } = [];
    public bool[] Labels { get; } = Enumerable.Repeat(true, 8).ToArray();
    public Surface Surface
    {
        get;
    } = new()
    {
        Vertices = [[-2, -2, 10], [2, -2, 10], [2, 2, 10], [-2, 2, 10],
            [-.5, -.5, 10], [.5, -.5, 10], [.5, .5, 10], [-.5, .5, 10]],
        Faces = [[0, 1, 5], [0, 5, 4], [1, 2, 6], [1, 6, 5], [2, 3, 7], [2, 7, 6], [3, 0, 4], [3, 4, 7]],
        SourceImages = Enumerable.Repeat("left", 8).ToList()
    };

    public VegetationHoleRepairFixture()
    {
        Project.Settings.OptimiseVegetation = true;
        foreach (var id in new[] { "left", "middle", "right" })
        {
            Project.Images.Add(new Photo { Id = id, Width = 32, Height = 32, FocalPixels = 32 });
            Scene.Cameras.Add(new CameraPose { ImageId = id, Centre = [id == "left" ? -1 : id == "right" ? 1 : 0, 0, 0] });
            Maps.Add(new DepthMap { ImageId = id, Width = 32, Height = 32, Depth = Enumerable.Repeat(10.5f, 1024).ToArray() });
            Semantics.Add(id, new SemanticMap
            {
                ImageId = id,
                Width = 4,
                Height = 4,
                Vegetation = Enumerable.Repeat((byte)255, 16).ToArray(),
                Rock = new byte[16],
                Sky = new byte[16]
            });
        }
    }

    public SurfaceHoleRepairResult Repair()
    {
        return SurfaceVegetationHoleRepair.Fill(Surface, Labels, Project, Scene, Maps, Semantics, .15, default);
    }
}
