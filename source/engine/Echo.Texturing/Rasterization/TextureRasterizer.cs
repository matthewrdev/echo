using System.Runtime.InteropServices;
using Echo.Compute;
using Echo.Geometry;
using Echo.Meshing.Geometry;
using Echo.Imaging;
using Echo.Models;
using Echo.Projects;
using Echo.Storage.Resources;
using Echo.Storage;
using Echo.Texturing.Charts;
using Echo.Texturing.Layout;
using Echo.Texturing.Seams;
using Echo.Texturing.Reuse;
using SkiaSharp;

namespace Echo.Texturing.Rasterization;

public sealed class TextureRasterizer : ITextureRasterizer
{
    private readonly IRasterImageService images;
    private readonly IComputeService? compute;
    private readonly ITexturePhotoRestorer photoRestorer;

    public TextureRasterizer(IRasterImageService images, ITexturePhotoRestorer photoRestorer, IComputeService? compute = null)
    {
        this.images = images;
        this.photoRestorer = photoRestorer;
        this.compute = compute;
    }

    /// <summary>Projects source photographs into atlas triangles, applies corrections and fills texture padding.</summary>
    public double Paint(IProjectPaths store, ProjectData project, ReconstructionScene scene, Surface mesh,
        TextureResult texture, IReadOnlyList<TexturePatch> patches, SKBitmap atlas, CancellationToken cancellation,
        Action<OperationProgress>? progress = null, WorkBuffers? work = null,
        IReadOnlyDictionary<string, SemanticMap>? semantics = null, TexturePhotographCache? photographs = null)
    {
        try
        {
            return PaintAtlas(store, project, scene, mesh, texture, atlas, cancellation, progress, work, true, semantics, photographs);
        }
        catch (ComputeException) when (project.Settings.ComputeBackend == ComputeBackend.Auto)
        {
            return PaintAtlas(store, project, scene, mesh, texture, atlas, cancellation, progress, work, false, semantics, photographs);
        }
    }

    private double PaintAtlas(IProjectPaths store, ProjectData project, ReconstructionScene scene, Surface mesh,
        TextureResult texture, SKBitmap atlas, CancellationToken cancellation,
        Action<OperationProgress>? progress, WorkBuffers? work, bool useCompute, IReadOnlyDictionary<string, SemanticMap>? semantics, TexturePhotographCache? photographs)
    {
        var size = texture.Size;
        var geometry = new SurfaceGeometryReader(mesh);
        var photographedFaces = mesh.SourceImages.Count(source => !string.IsNullOrEmpty(source));
        progress?.Invoke(new OperationProgress("Texture projection", "Preparing photographic projection…", 0, photographedFaces, "triangles"));

        var directLayout = CanPaintDirectly(atlas, size);
        var swapTargetRedBlue = directLayout && atlas.ColorType == SKColorType.Rgba8888;
        if (atlas.Width != size || atlas.Height != size)
        {
            throw new EchoException("Atlas dimensions do not match the texture layout.");
        }

        SKColor[]? managedTarget = directLayout ? null : new SKColor[checked(size * size)];
        Span<SKColor> target = managedTarget != null
            ? managedTarget : MemoryMarshal.Cast<byte, SKColor>(atlas.GetPixelSpan());
        target.Clear();

        // Sky-guard remapping retains the CPU sampler until its discrete lookup
        // is represented in the device input contract.
        var canAccelerateProjection = useCompute && !project.Settings.TextureSuppressSky && size <= 8192;
        using var painting = canAccelerateProjection ? compute?.Open(project.Settings.ComputeBackend, cancellation) : null;
        var projectionCompute = painting == null ? null : new TextureProjectionCompute(painting, size, target);
        var topology = mesh.SourceImages.Any(string.IsNullOrEmpty)
            ? SurfaceTopologyBuilder.Build(mesh, cancellation, work) : null;
        var completion = topology == null ? null : new TextureCompletionSamples(topology.WeldedVertices);
        var projection = ProjectPhotographs(store, project, scene, mesh, geometry, texture, target, projectionCompute,
            completion, photographedFaces, cancellation, progress, semantics, photographs);
        painting?.Dispose();
        progress?.Invoke(new OperationProgress("Texture projection", "Photographic projection complete.", projection.CompletedFaces, photographedFaces, "triangles"));

        var painted = projection.PaintedTexels;
        if (completion != null)
        {
            painted += PaintUnobservedFaces(mesh, geometry, texture, target, completion, cancellation, progress);
        }

        painted += TextureSharedSwatches.Paint(target, size, texture.SharedSwatches);
        MakeCoveredTexelsOpaque(target);
        ApplyPhotographicCorrections(store, project, scene, mesh, texture, target, cancellation, progress, work, topology);
        FillAtlasPadding(project.Settings, texture, target, useCompute, cancellation, progress);
        PublishAtlasPixels(atlas, target, managedTarget, swapTargetRedBlue, progress);

        return (double)painted / (size * size);
    }

    private bool CanPaintDirectly(SKBitmap atlas, int size)
    {
        var byteColour = atlas.ColorType is SKColorType.Bgra8888 or SKColorType.Rgba8888;
        var contiguousNativePixels = BitConverter.IsLittleEndian && byteColour && atlas.RowBytes == size * sizeof(uint);
        return contiguousNativePixels;
    }

    private TextureProjectionResult ProjectPhotographs(IProjectPaths store, ProjectData project, ReconstructionScene scene,
        Surface mesh, SurfaceGeometryReader geometry, TextureResult texture, Span<SKColor> target, TextureProjectionCompute? projectionCompute,
        TextureCompletionSamples? completion, int photographedFaces, CancellationToken cancellation,
        Action<OperationProgress>? progress, IReadOnlyDictionary<string, SemanticMap>? semantics, TexturePhotographCache? photographs)
    {
        var settings = project.Settings;
        var size = texture.Size;
        var photos = project.Images.ToDictionary(photo => photo.Id);
        var cameras = scene.Cameras.ToDictionary(camera => camera.ImageId);
        long painted = 0;
        var completedFaces = 0;
        Span<V3> projected = stackalloc V3[3];
        Span<V3> corrections = stackalloc V3[3];
        Span<TextureCoordinate> uv = stackalloc TextureCoordinate[3];

        foreach (var group in Enumerable.Range(0, mesh.Faces.Count).GroupBy(index => mesh.SourceImages[index]))
        {
            if (string.IsNullOrEmpty(group.Key))
            {
                continue;
            }

            progress?.Invoke(new OperationProgress("Texture projection", $"Projecting photograph {photos[group.Key].Name}…", completedFaces, photographedFaces, "triangles"));
            var photo = photos[group.Key];
            var camera = cameras[group.Key];
            var projection = new CameraProjector(photo, camera);
            using var uncached = photographs == null ? SKBitmap.Decode(store.PathFor(photo.Source)) : null;
            using var lease = photographs?.Acquire(store.PathFor(photo.Source));
            var source = lease?.Bitmap ?? uncached!;
            var pixels = images.BorrowPixels(source, out var swapRedBlue);
            var skyGuard = settings.TextureSuppressSky
                ? TextureSkyGuardBuilder.Build(pixels, source.Width, source.Height, swapRedBlue, settings.TextureSkyMarginPixels, cancellation, semantics?.GetValueOrDefault(photo.Id))
                : null;
            projectionCompute?.Source(pixels, source.Width, source.Height, swapRedBlue);

            foreach (var index in group)
            {
                cancellation.ThrowIfCancellationRequested();
                if (completedFaces++ % 10000 == 0)
                {
                    progress?.Invoke(new OperationProgress("Texture projection", "Projecting source pixels into the atlas…", completedFaces, photographedFaces, "triangles"));
                }

                var face = geometry.Face(index);
                for (var corner = 0; corner < 3; corner++)
                {
                    projected[corner] = projection.Project(geometry.Vertex(face[corner]))
                        ?? throw new EchoException("Texture source lies behind its assigned camera.");
                    var offsets = texture.Corrections?.CornerOffsets;
                    corrections[corner] = offsets is { Length: > 0 } ? offsets[index * 3 + corner] : default;
                    var coordinate = texture.Uvs[face[corner]];
                    uv[corner] = new TextureCoordinate(coordinate[0], coordinate[1]);

                    if (completion != null)
                    {
                        var pixel = TextureSampling.Bilinear(pixels, source.Width, source.Height, projected[corner].X, projected[corner].Y, skyGuard);
                        if (pixel.Alpha == 0)
                        {
                            continue;
                        }

                        var colour = new V3(swapRedBlue ? pixel.Blue : pixel.Red, pixel.Green, swapRedBlue ? pixel.Red : pixel.Blue) + corrections[corner];
                        colour = new V3(Math.Clamp(colour.X, 0, 255), Math.Clamp(colour.Y, 0, 255), Math.Clamp(colour.Z, 0, 255));
                        var vertex = completion.WeldedVertices[face[corner]];
                        completion.ColourSums[vertex] += colour;
                        completion.ColourWeights[vertex]++;
                    }
                }

                if (texture.IsSharedFace(index))
                {
                    continue;
                }

                if (projectionCompute != null)
                {
                    projectionCompute.Add(uv, projected, corrections);
                }
                else
                {
                    painted += PaintTriangle(target, size, pixels, source.Width, source.Height, uv, projected, corrections, swapRedBlue, skyGuard: skyGuard);
                }
            }

            GC.KeepAlive(source);
        }

        if (projectionCompute != null)
        {
            projectionCompute.Read(target);
            foreach (var pixel in target)
            {
                painted += pixel.Alpha == 0 ? 0 : 1;
            }
        }

        return new TextureProjectionResult(painted, completedFaces);
    }

    private long PaintUnobservedFaces(Surface mesh, SurfaceGeometryReader geometry, TextureResult texture, Span<SKColor> target,
        TextureCompletionSamples completion, CancellationToken cancellation, Action<OperationProgress>? progress)
    {
        var size = texture.Size;
        progress?.Invoke(new OperationProgress("Inferred texture completion", "Extending visible boundary colours onto unobserved surfaces…"));
        var colours = TextureColourCompletion.Extend(mesh, completion.WeldedVertices, completion.ColourSums, completion.ColourWeights, cancellation);
        long painted = 0;
        Span<TextureCoordinate> uv = stackalloc TextureCoordinate[3];
        Span<V3> fill = stackalloc V3[3];

        for (var index = 0; index < mesh.Faces.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!string.IsNullOrEmpty(mesh.SourceImages[index]) || texture.IsSharedFace(index))
            {
                continue;
            }

            var face = geometry.Face(index);
            for (var corner = 0; corner < 3; corner++)
            {
                var coordinate = texture.Uvs[face[corner]];
                uv[corner] = new TextureCoordinate(coordinate[0], coordinate[1]);
                fill[corner] = colours[completion.WeldedVertices[face[corner]]];
            }

            painted += PaintTriangle(target, size, [], 0, 0, uv, [], [], false, fill);
        }

        return painted;
    }

    private void MakeCoveredTexelsOpaque(Span<SKColor> target)
    {
        // Alpha temporarily records subpixel coverage, never opacity. Make every
        // covered texel opaque before extending colours outside UV island edges.
        for (var index = 0; index < target.Length; index++)
        {
            if (target[index].Alpha != 0)
            {
                target[index] = target[index].WithAlpha(255);
            }
        }
    }

    private void ApplyPhotographicCorrections(IProjectPaths store, ProjectData project, ReconstructionScene scene,
        Surface mesh, TextureResult texture, Span<SKColor> target, CancellationToken cancellation,
        Action<OperationProgress>? progress, WorkBuffers? work, SurfaceTopology? topology)
    {
        var size = texture.Size;
        if (project.Settings.TextureSeamBlendPixels > 0)
        {
            progress?.Invoke(new OperationProgress("Seam softening", "Softening residual photographic seams…"));
            TextureSeamSoftener.Apply(target, size, mesh, texture.Uvs, project.Settings.TextureSeamBlendPixels, cancellation, work, texture.SharedFaces, topology);
        }

        photoRestorer.Apply(store, project, scene, mesh, texture, target, cancellation, progress);
    }

    private void FillAtlasPadding(Settings settings, TextureResult texture, Span<SKColor> target,
        bool useCompute, CancellationToken cancellation, Action<OperationProgress>? progress)
    {
        var size = texture.Size;
        var gutter = texture.GutterPixels > 0 ? texture.GutterPixels : settings.TextureGutter;
        progress?.Invoke(new OperationProgress("Atlas gutters", "Extending colour into atlas gutters…"));
        if (!useCompute || !TexturePaddingCompute.TryExtend(compute, settings.ComputeBackend, target, size, gutter, cancellation))
        {
            TexturePadding.Extend(target, size, gutter, cancellation, progress);
        }

        TextureBackground.Fill(target, size, cancellation, progress);
    }

    private void PublishAtlasPixels(SKBitmap atlas, Span<SKColor> target, SKColor[]? managedTarget,
        bool swapTargetRedBlue, Action<OperationProgress>? progress)
    {
        progress?.Invoke(new OperationProgress("Atlas pixels", "Finalising atlas pixels…", 0, target.Length, "pixels"));
        for (var index = 0; index < target.Length; index++)
        {
            var colour = target[index].Alpha == 0 ? new SKColor(48, 52, 58) : target[index];
            // Painting/padding use logical SKColor values; publish native channel order only
            // once every pixel is opaque. Skia never reads the temporary padding alpha marks.
            target[index] = swapTargetRedBlue ? new SKColor(colour.Blue, colour.Green, colour.Red) : colour;
        }

        if (managedTarget != null)
        {
            atlas.Pixels = managedTarget;
        }

        GC.KeepAlive(atlas);
        progress?.Invoke(new OperationProgress("Atlas pixels", "Atlas pixels finalised.", target.Length, target.Length, "pixels"));
    }

    private long PaintTriangle(Span<SKColor> target, int size, ReadOnlySpan<SKColor> source, int width, int height,
        ReadOnlySpan<TextureCoordinate> uv, ReadOnlySpan<V3> projected, ReadOnlySpan<V3> corrections,
        bool swapRedBlue, ReadOnlySpan<V3> fill = default, TextureSkyGuard? skyGuard = null)
    {
        var x0 = uv[0].X * size;
        var y0 = uv[0].Y * size;
        var x1 = uv[1].X * size;
        var y1 = uv[1].Y * size;
        var x2 = uv[2].X * size;
        var y2 = uv[2].Y * size;
        var determinant = (y1 - y2) * (x0 - x2) + (x2 - x1) * (y0 - y2);
        if (Math.Abs(determinant) < 1e-10)
        {
            return 0;
        }

        var left = Math.Max(0, (int)Math.Floor(Math.Min(x0, Math.Min(x1, x2))));
        var right = Math.Min(size - 1, (int)Math.Ceiling(Math.Max(x0, Math.Max(x1, x2))));
        var top = Math.Max(0, (int)Math.Floor(Math.Min(y0, Math.Min(y1, y2))));
        var bottom = Math.Min(size - 1, (int)Math.Ceiling(Math.Max(y0, Math.Max(y1, y2))));
        long painted = 0;
        for (var y = top; y <= bottom; y++)
        {
            for (var x = left; x <= right; x++)
            {
                var red = 0;
                var green = 0;
                var blue = 0;
                var coverage = 0;
                for (var sampleY = 0; sampleY < 2; sampleY++)
                {
                    for (var sampleX = 0; sampleX < 2; sampleX++)
                    {
                        var px = x + .25 + sampleX * .5;
                        var py = y + .25 + sampleY * .5;
                        var a = ((y1 - y2) * (px - x2) + (x2 - x1) * (py - y2)) / determinant;
                        var b = ((y2 - y0) * (px - x2) + (x0 - x2) * (py - y2)) / determinant;
                        var c = 1 - a - b;
                        var outside = a < -1e-7 || b < -1e-7 || c < -1e-7;
                        if (outside)
                        {
                            continue;
                        }

                        if (fill.Length == 3)
                        {
                            var colour = fill[0] * a + fill[1] * b + fill[2] * c;
                            red += (int)Math.Clamp(colour.X, 0, 255);
                            green += (int)Math.Clamp(colour.Y, 0, 255);
                            blue += (int)Math.Clamp(colour.Z, 0, 255);
                        }
                        else
                        {
                            var depth = a * projected[0].Z + b * projected[1].Z + c * projected[2].Z;
                            var sx = (a * projected[0].X * projected[0].Z + b * projected[1].X * projected[1].Z + c * projected[2].X * projected[2].Z) / depth;
                            var sy = (a * projected[0].Y * projected[0].Z + b * projected[1].Y * projected[1].Z + c * projected[2].Y * projected[2].Z) / depth;
                            if (skyGuard != null && !skyGuard.TryAdjust(ref sx, ref sy))
                            {
                                continue;
                            }

                            var colour = TextureSampling.Bilinear(source, width, height, sx, sy);
                            var correction = corrections[0] * a + corrections[1] * b + corrections[2] * c;
                            red += (int)Math.Clamp((swapRedBlue ? colour.Blue : colour.Red) + correction.X, 0, 255);
                            green += (int)Math.Clamp(colour.Green + correction.Y, 0, 255);
                            blue += (int)Math.Clamp((swapRedBlue ? colour.Red : colour.Blue) + correction.Z, 0, 255);
                        }

                        coverage++;
                    }
                }

                if (coverage == 0)
                {
                    continue;
                }

                var index = y * size + x;
                var previous = target[index];
                if (previous.Alpha == 0)
                {
                    painted++;
                }

                var total = previous.Alpha + coverage;
                target[index] = new SKColor((byte)((red + previous.Red * previous.Alpha) / total),
                    (byte)((green + previous.Green * previous.Alpha) / total),
                    (byte)((blue + previous.Blue * previous.Alpha) / total), (byte)Math.Min(255, total));
            }
        }

        return painted;
    }
}
