using Echo.Models;
using Echo.Texturing.Layout;
using SkiaSharp;

namespace Echo.Texturing.Reuse;

public sealed class TextureIslandReuser : ITextureIslandReuser
{
    private readonly ITexturePatchPacker packer;

    public TextureIslandReuser(ITexturePatchPacker packer)
    {
        this.packer = packer;
    }

    public bool Apply(Settings settings, TextureLayout layout, TextureResult texture, SKBitmap atlas,
        CancellationToken cancellation, Action<string>? progress = null)
    {
        cancellation.ThrowIfCancellationRequested();
        if (!settings.TextureReuseIslands)
        {
            return false;
        }

        var hasPhotoEditing = settings.TextureCorrectLensFlare || settings.TextureRestoration is { Strokes.Count: > 0 };
        if (hasPhotoEditing)
        {
            progress?.Invoke("Keeping islands unique to preserve photo restoration and lens flare correction.");
            return false;
        }

        progress?.Invoke("Comparing texture islands for colour and pattern reuse…");
        var groups = Classify(settings, layout, texture, atlas, cancellation);
        if (groups.Count == 0)
        {
            progress?.Invoke("No matching islands within the reuse tolerances.");
            return false;
        }

        var resolution = new TextureResolutionPlan(texture.Size, texture.GutterPixels, settings.TexturePackingDivisor);
        // A uniform colour needs only a small interior; the packer still reserves
        // the normal filtering gutter around it at the smallest atlas size.
        var side = 2 * resolution.Scale / texture.TexelsPerWorldUnit;
        var shared = new Dictionary<int, TextureReuseGroup>();
        foreach (var group in groups)
        {
            var width = group.Pattern == null ? side : group.Pattern.ExtentX / texture.TexelsPerWorldUnit;
            var height = group.Pattern == null ? side : group.Pattern.ExtentY / texture.TexelsPerWorldUnit;
            PrepareSwatch(group.Swatch, width, height);
            foreach (var island in group.Islands)
            {
                shared.Add(island, group);
            }
        }

        var unique = new Dictionary<int, TexturePatch>();
        for (var index = 0; index < layout.Patches.Count; index++)
        {
            if (!shared.ContainsKey(index))
            {
                unique.Add(index, Copy(layout.Patches[index]));
            }
        }

        var packed = unique.Values.Concat(groups.Select(group => group.Swatch)).ToArray();
        progress?.Invoke($"Island reuse candidates: {shared.Count:N0} islands in {groups.Count:N0} groups; {unique.Count:N0} unique islands remain.");
        var scale = packer.TryPack(packed, resolution.MinimumSize, resolution.MinimumGutter, cancellation, progress, settings.ComputeBackend);
        progress?.Invoke($"Island reuse packing: {texture.TexelsPerWorldUnit:F6} → {(scale.GetValueOrDefault() * resolution.Scale):F6} texels/unit ({100 * (scale.GetValueOrDefault() * resolution.Scale / texture.TexelsPerWorldUnit - 1):F3}%).");
        var improved = scale.HasValue && scale.Value * resolution.Scale >= texture.TexelsPerWorldUnit;
        if (!improved)
        {
            progress?.Invoke("Island reuse would reduce texture density; keeping the original atlas.");
            return false;
        }

        Remap(layout, texture, unique, shared, scale!.Value, resolution, cancellation);
        texture.SharedSwatches = groups.Select(group => new TextureSharedSwatch(
            new SKRect((float)(group.Swatch.AtlasBounds.Left * resolution.Scale),
                (float)(group.Swatch.AtlasBounds.Top * resolution.Scale),
                (float)(group.Swatch.AtlasBounds.Right * resolution.Scale),
                (float)(group.Swatch.AtlasBounds.Bottom * resolution.Scale)), group.Colour, group.Pattern, group.Swatch.QuarterTurns)).ToArray();
        texture.ReusedIslandCount = shared.Count;
        texture.SharedSwatchCount = groups.Count;
        texture.ReusedPatternIslandCount = groups.Where(group => group.Pattern != null).Sum(group => group.Islands.Count);
        texture.SharedPatternCount = groups.Count(group => group.Pattern != null);
        texture.ChartCount = packed.Length;
        texture.TexelsPerWorldUnit = scale.Value * resolution.Scale;
        var vegetationIslands = groups.Where(group => group.Vegetation).Sum(group => group.Islands.Count);
        var vegetationSwatches = groups.Count(group => group.Vegetation);
        progress?.Invoke($"Reusing {shared.Count:N0} islands in {groups.Count:N0} shared patches, including {texture.ReusedPatternIslandCount:N0} textured islands in {texture.SharedPatternCount:N0} patterns and {vegetationIslands:N0} vegetation islands in {vegetationSwatches:N0} vegetation swatches; rebaking photographs at higher resolution…");
        return true;
    }

    private List<TextureReuseGroup> Classify(Settings settings, TextureLayout layout, TextureResult texture,
        SKBitmap atlas, CancellationToken cancellation)
    {
        var priorities = TexturePriorityBudget.Classify(texture.Surface!, settings.TexturePriority, cancellation);
        var excluded = new HashSet<int>();
        var faceOffset = 0;
        for (var index = 0; index < layout.Patches.Count; index++)
        {
            var count = layout.Patches[index].Faces.Count;
            if (priorities != null && Enumerable.Range(faceOffset, count).Any(face => priorities[face] > 0))
            {
                excluded.Add(index);
            }

            faceOffset += count;
        }

        var vegetation = settings.OptimiseVegetation
            ? TextureVegetationSwatchPlanner.Group(atlas, layout, excluded, cancellation)
            : [];
        foreach (var group in vegetation)
        {
            excluded.UnionWith(group.Islands);
        }

        var buckets = new Dictionary<int, List<TextureReuseGroup>>();
        var groups = new List<TextureReuseGroup>();
        var patterns = new List<TexturePatternCandidate>();
        var step = Math.Max(1, settings.TextureReuseColourTolerance);
        for (var index = 0; index < layout.Patches.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var patch = layout.Patches[index];
            if (excluded.Contains(index))
            {
                continue;
            }

            var colour = TextureIslandClassifier.Measure(atlas, patch, layout.TexelsPerWorldUnit, settings.TextureReuseVariationTolerance, cancellation);
            if (colour == null)
            {
                if (Math.Max(patch.AtlasBounds.Width, patch.AtlasBounds.Height) <= 32)
                {
                    patterns.Add(new TexturePatternCandidate(index, TexturePatternCapture.Capture(atlas, patch)));
                }

                continue;
            }

            var centre = colour.Centre;
            TextureReuseGroup? match = null;
            for (var r = Math.Max(0, centre.Red / step - 1); r <= Math.Min(255, centre.Red / step + 1) && match == null; r++)
            {
                for (var g = Math.Max(0, centre.Green / step - 1); g <= Math.Min(255, centre.Green / step + 1) && match == null; g++)
                {
                    for (var b = Math.Max(0, centre.Blue / step - 1); b <= Math.Min(255, centre.Blue / step + 1) && match == null; b++)
                    {
                        if (buckets.TryGetValue((r << 16) | (g << 8) | b, out var candidates))
                        {
                            match = candidates.FirstOrDefault(group => TextureIslandClassifier.Matches(colour, group.Colour,
                                settings.TextureReuseColourTolerance, settings.TextureReuseVariationTolerance));
                        }
                    }
                }
            }

            if (match == null)
            {
                match = new TextureReuseGroup(centre);
                groups.Add(match);
                var key = ((centre.Red / step) << 16) | ((centre.Green / step) << 8) | (centre.Blue / step);
                if (!buckets.TryGetValue(key, out var bucket))
                {
                    bucket = [];
                    buckets.Add(key, bucket);
                }

                bucket.Add(match);
            }

            match.Islands.Add(index);
        }

        var reusable = groups.Where(group => group.Islands.Count > 1).ToList();
        reusable.AddRange(TexturePatternMatcher.Group(patterns, settings, cancellation));
        reusable.AddRange(vegetation);
        return reusable;
    }

    private void Remap(TextureLayout layout, TextureResult texture, IReadOnlyDictionary<int, TexturePatch> unique,
        IReadOnlyDictionary<int, TextureReuseGroup> shared, double scale, TextureResolutionPlan resolution,
        CancellationToken cancellation)
    {
        texture.SharedFaces = new bool[texture.Surface!.Faces.Count];
        var vertexIndex = 0;
        var faceIndex = 0;
        for (var index = 0; index < layout.Patches.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var original = layout.Patches[index];
            var reused = shared.TryGetValue(index, out var group);
            var target = reused ? group!.Swatch : unique[index];
            foreach (var vertex in original.Coordinates)
            {
                var point = target.Coordinate(reused ? 0 : vertex.Key, target.QuarterTurns);
                if (reused)
                {
                    var source = original.Coordinate(vertex.Key, original.QuarterTurns);
                    var sourceRotated = original.QuarterTurns % 2 != 0;
                    var u = source.X / (sourceRotated ? original.Bounds.Height : original.Bounds.Width);
                    var v = source.Y / (sourceRotated ? original.Bounds.Width : original.Bounds.Height);
                    var matched = TexturePatternTransform.Rotate(u, v, group!.Rotations.GetValueOrDefault(index));
                    var packed = TexturePatternTransform.Rotate(matched.X, matched.Y, target.QuarterTurns);
                    var rotated = target.QuarterTurns % 2 != 0;
                    point = new Echo.Texturing.Charts.TextureCoordinate(
                        packed.X * (rotated ? target.Bounds.Height : target.Bounds.Width),
                        packed.Y * (rotated ? target.Bounds.Width : target.Bounds.Height));
                }

                texture.Uvs[vertexIndex++] = [(target.AtlasBounds.Left + point.X * scale) / resolution.MinimumSize,
                    (target.AtlasBounds.Top + point.Y * scale) / resolution.MinimumSize];
            }

            for (var face = 0; face < original.Faces.Count; face++)
            {
                texture.SharedFaces[faceIndex++] = reused;
            }
        }
    }

    private void PrepareSwatch(TexturePatch swatch, double width, double height)
    {
        swatch.Bounds = new SKRect(0, 0, (float)width, (float)height);
        swatch.Coordinates.Add(0, [0, 0]);
        swatch.Coordinates.Add(1, [width, 0]);
        swatch.Coordinates.Add(2, [width, height]);
        swatch.Coordinates.Add(3, [0, height]);
        swatch.Triangles.Add([0, 1, 2]);
        swatch.Triangles.Add([0, 2, 3]);
    }

    private TexturePatch Copy(TexturePatch source)
    {
        var copy = new TexturePatch { Bounds = source.Bounds };
        copy.Faces.AddRange(source.Faces);
        copy.Triangles.AddRange(source.Triangles);
        foreach (var vertex in source.SourceVertices)
        {
            copy.SourceVertices.Add(vertex.Key, vertex.Value);
        }

        foreach (var coordinate in source.Coordinates)
        {
            copy.Coordinates.Add(coordinate.Key, (double[])coordinate.Value.Clone());
        }

        return copy;
    }
}
