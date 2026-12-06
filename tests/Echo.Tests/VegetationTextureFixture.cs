using Echo.Models;

namespace Echo.Tests;

internal sealed class VegetationTextureFixture
{
    public VegetationTextureFixture()
    {
        Surface = new Surface
        {
            Vertices = [[-1, -1, 10], [1, -1, 10], [0, 1, 10], [3, -1, 10], [5, -1, 10], [4, 1, 10]],
            Faces = [[0, 1, 2], [3, 4, 5]],
            SourceImages = ["left", "left"]
        };
        foreach (var id in new[] { "left", "right" })
        {
            Project.Images.Add(new Photo { Id = id, Width = 64, Height = 64, FocalPixels = 64 });
            Scene.Cameras.Add(new CameraPose { ImageId = id, Centre = [id == "left" ? -.1 : .1, 0, 0] });
            Maps.Add(new DepthMap { ImageId = id, Width = 64, Height = 64, Depth = Enumerable.Repeat(10f, 4096).ToArray() });
            var vegetation = new byte[4096];
            var rock = Enumerable.Repeat((byte)255, 4096).ToArray();
            for (var y = 26; y < 38; y++)
            {
                for (var x = 26; x < 38; x++)
                {
                    vegetation[y * 64 + x] = 255;
                    rock[y * 64 + x] = 0;
                }
            }

            Semantics.Add(id, new SemanticMap { ImageId = id, Width = 64, Height = 64, Vegetation = vegetation, Rock = rock });
        }
    }

    public ProjectData Project { get; } = new();
    public ReconstructionScene Scene { get; } = new();
    public Surface Surface
    {
        get;
    }
    public List<DepthMap> Maps { get; } = [];
    public Dictionary<string, SemanticMap> Semantics { get; } = [];
}
