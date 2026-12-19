using Echo.Composition;
using Echo.Export;
using Echo.Pipeline.Exporting;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using System.Numerics;
using System.Text.Json;

namespace Echo.Assets;

/// <summary>Composition root for hosts processing standalone GLBs without a project or CLI.</summary>
public sealed class AssetSession : IDisposable
{
    private readonly ServiceProvider services;
    private readonly ITexturedGlbReader reader;
    private readonly IGlbRemesher remesher;

    public AssetSession()
    {
        services = new ServiceCollection().AddEchoEngine().BuildServiceProvider();
        reader = services.GetRequiredService<ITexturedGlbReader>();
        remesher = services.GetRequiredService<IGlbRemesher>();
    }

    public IReadOnlyList<ModelLodOutput> Remesh(string input, string outputDirectory, IReadOnlyList<RemeshLevel> levels,
        bool draco, int jpegQuality, bool rebake, CancellationToken cancellation = default)
    {
        return remesher.Run(input, outputDirectory, levels, draco, jpegQuality, cancellation, rebake, directoryOutput: true);
    }

    // BCL-only boundary for hosts loading a different version of SkiaSharp in another assembly context.
    public void RemeshJson(string input, string outputDirectory, string levelsJson, bool draco, int jpegQuality, bool rebake)
    {
        var levels = JsonSerializer.Deserialize<RemeshLevel[]>(levelsJson) ?? throw new InvalidDataException("Missing levels.");
        Remesh(input, outputDirectory, levels, draco, jpegQuality, rebake);
    }

    public void WriteTriangles(string input, Stream destination, bool ignoreNodeRotations)
    {
        reader.WriteTriangles(input, destination, ignoreNodeRotations);
    }

    /// <summary>Returns packed RGBA pixels. Uncovered pixels have zero alpha.</summary>
    public byte[] Preview(string input, Matrix4x4 worldToClip, int width, int height)
    {
        var model = reader.Read(input, default);
        using var atlas = SKBitmap.Decode(model.Atlas) ?? throw new InvalidDataException("Invalid image.");
        return SurfacePreview.Render(model, atlas, worldToClip, width, height);
    }

    public void Dispose()
    {
        services.Dispose();
    }
}
