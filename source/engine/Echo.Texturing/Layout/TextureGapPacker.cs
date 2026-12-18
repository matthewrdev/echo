using Echo.Compute;
using Echo.Telemetry;
using Echo.Models;
using SkiaSharp;

namespace Echo.Texturing.Layout;

public sealed class TextureGapPacker : ITextureGapPacker
{
    private readonly ITexturePlacementAccelerator[] accelerators;
    private readonly IComputeService? compute;
    private readonly IPerformanceTrace? trace;
    private readonly ITextureProfilePacker profiles;

    public TextureGapPacker(IEnumerable<ITexturePlacementAccelerator> accelerators, ITextureProfilePacker profiles,
        IComputeService? compute = null, IPerformanceTrace? trace = null)
    {
        this.accelerators = accelerators.ToArray();
        this.compute = compute;
        this.trace = trace;
        this.profiles = profiles;
    }

    public double Improve(IReadOnlyList<TexturePatch> patches, int size, int gutter, double baseline,
        CancellationToken cancellation, Action<string>? progress = null, ComputeBackend backend = ComputeBackend.Auto,
        long? maximumCandidates = null)
    {
        // Preserve search effort per grid pixel when packing above the automatic resolution.
        // Explicit budgets remain absolute for callers comparing bounded searches.
        var gridScale = Math.Max(1, size / 2048);
        var budget = new TexturePackingBudget(maximumCandidates ?? 128L * 1024 * 1024 * gridScale * gridScale);
        if (!Enum.IsDefined(backend))
        {
            throw new ArgumentException("Choose auto, cpu or metal for texture packing.", nameof(backend));
        }

        if (patches.Count < 2 || maximumCandidates == 0)
        {
            return baseline;
        }

        const int cellSize = 2;
        var upper = ScaleLimit(patches, size, gutter, cellSize);
        if (upper <= baseline)
        {
            return baseline;
        }

        var best = Capture(patches);
        var lower = baseline;
        // Pack the large silhouettes first, then index their real padded cavities.
        // Only complete layouts can replace the existing successful arrangement.
        var adaptive = patches[0].DetailScale.HasValue;
        var smallLimit = (adaptive ? 144 : 32) * gridScale;
        var cavityUpper = Math.Min(upper, baseline * 1.3);
        for (var iteration = 0; iteration < 7 && !budget.Exhausted; iteration++)
        {
            cancellation.ThrowIfCancellationRequested();
            var candidate = (lower + cavityUpper) * .5;
            if (TryPackCavities(patches, size, gutter, candidate, budget, cancellation, progress, smallLimit))
            {
                lower = candidate;
                best = Capture(patches);
                progress?.Invoke($"Filled chart cavities at pixel precision: {100 * (lower / baseline - 1):F2}% higher texture density.");
            }
            else
            {
                cavityUpper = candidate;
            }
        }

        // The adaptive pass already searches the small islands at pixel
        // precision. Retain its best complete placement before returning.
        if (adaptive)
        {
            Restore(patches, best);
            return lower;
        }

        using var session = Open(size / cellSize, backend, cancellation, progress);
        var accelerated = session != null;
        progress?.Invoke($"Filling gaps between intact UV islands with {(session == null ? "CPU" : $"{session.Backend} ({session.Device})")}…");
        try
        {
            for (var iteration = 0; iteration < 8; iteration++)
            {
                cancellation.ThrowIfCancellationRequested();
                var candidate = (lower + upper) * .5;
                var packed = TryPack(patches, size, gutter, candidate, cellSize, session, ref accelerated, cancellation, progress, backend, budget);
                if (budget.Exhausted)
                {
                    progress?.Invoke("Gap search reached its candidate budget; retaining the best complete layout.");
                    break;
                }

                if (packed)
                {
                    lower = candidate;
                    best = Capture(patches);
                }
                else
                {
                    upper = candidate;
                }

                progress?.Invoke($"Gap packing {iteration + 1}/8: texture density {100 * (lower / baseline - 1):F2}% above the skyline layout.");
            }
        }
        finally
        {
            Restore(patches, best);
        }

        return lower;
    }

    private bool TryPackCavities(IReadOnlyList<TexturePatch> patches,
        int size, int gutter, double scale, TexturePackingBudget budget, CancellationToken cancellation, Action<string>? progress,
        int smallLimit = 32)
    {
        var large = patches.Where(patch => Math.Max(patch.Bounds.Width, patch.Bounds.Height) * scale > smallLimit).ToArray();
        if (!profiles.TryPack(large, size, gutter, scale, cancellation))
        {
            progress?.Invoke($"Cavity search: {large.Length:N0} large charts exceed the atlas at {scale:F3} texels/unit.");
            return false;
        }

        var atlas = new TextureAtlasOccupancy(size);
        foreach (var patch in large)
        {
            cancellation.ThrowIfCancellationRequested();
            var mask = TextureMaskBuilder.Build(patch, scale, 1, gutter, patch.QuarterTurns, cancellation);
            var x = (int)Math.Round(patch.AtlasBounds.Left - gutter);
            var y = (int)Math.Round(patch.AtlasBounds.Top - gutter);
            if (!atlas.CanPlace(mask, x, y))
            {
                progress?.Invoke("Cavity search: large-chart raster footprint did not fit its profile placement.");
                return false;
            }

            atlas.Place(mask, x, y);
        }

        var spaces = new TextureGapSpaces(atlas, cancellation);
        var inserted = 0;
        var gridScale = Math.Max(1, size / 2048);
        var exactRemaining = 8L * 1024 * 1024 * gridScale * gridScale;
        foreach (var patch in patches)
        {
            cancellation.ThrowIfCancellationRequested();
            if (Math.Max(patch.Bounds.Width, patch.Bounds.Height) * scale > smallLimit)
            {
                continue;
            }

            var masks = Enumerable.Range(0, 4)
                .Select(turn => TextureMaskBuilder.Build(patch, scale, 1, gutter, turn, cancellation)).ToArray();
            var placement = spaces.Take(masks, budget, cancellation);
            var rectangularFit = placement != null;
            var limitedExactSearch = false;
            if (placement == null)
            {
                var shapeBudget = new TexturePackingBudget(Math.Min(65536, budget.Remaining));
                var available = shapeBudget.Remaining;
                placement = spaces.FindShape(atlas, masks, shapeBudget, cancellation);
                if (!budget.TrySpend(available - shapeBudget.Remaining))
                {
                    return false;
                }
            }

            // Try exact placement at the first failed rectangular fit, including
            // larger small islands early in the insertion order.
            if (placement == null && exactRemaining > 0)
            {
                var exactBudget = new TexturePackingBudget(Math.Min(exactRemaining, budget.Remaining));
                var available = exactBudget.Remaining;
                placement = TextureMaskSearch.FindBudgeted(atlas, masks, size, cancellation, exactBudget);
                exactRemaining -= available - exactBudget.Remaining;
                limitedExactSearch = exactBudget.Exhausted;
                if (!budget.TrySpend(available - exactBudget.Remaining))
                {
                    return false;
                }
            }
            if (placement == null)
            {
                var reason = budget.Exhausted ? "candidate budget reached"
                    : limitedExactSearch ? "exact silhouette search budget reached" : "no fitting hole";
                progress?.Invoke($"Cavity search: inserted {inserted:N0}/{patches.Count - large.Length:N0} small charts at {scale:F3} texels/unit; {reason}.");
                return false;
            }

            var mask = masks[placement.QuarterTurns];
            var x = placement.X;
            var y = placement.Y;
            if (!atlas.CanPlace(mask, x, y))
            {
                throw new InvalidOperationException("A texture cavity intersects an occupied chart.");
            }

            atlas.Place(mask, x, y);
            spaces.Reclaim(atlas, mask, placement, rectangularFit, cancellation);
            inserted++;
            patch.QuarterTurns = mask.QuarterTurns;
            var rotated = mask.QuarterTurns % 2 != 0;
            patch.AtlasBounds = new SKRect(x + gutter, y + gutter,
                (float)(x + gutter + (rotated ? patch.Bounds.Height : patch.Bounds.Width) * scale),
                (float)(y + gutter + (rotated ? patch.Bounds.Width : patch.Bounds.Height) * scale));
        }

        return true;
    }

    internal bool TryPack(IReadOnlyList<TexturePatch> patches, int size, int gutter, double scale, int cellSize,
        ITexturePlacementSession? session, ref bool accelerated, CancellationToken cancellation, Action<string>? progress = null,
        ComputeBackend backend = ComputeBackend.Auto, TexturePackingBudget? budget = null)
    {
        var atlas = new TextureAtlasOccupancy(size / cellSize);
        var padding = (int)Math.Ceiling((double)gutter / cellSize) * cellSize;
        foreach (var patch in patches)
        {
            cancellation.ThrowIfCancellationRequested();
            var extent = Math.Max(patch.Bounds.Width, patch.Bounds.Height) * scale;
            if (Math.Ceiling(extent / cellSize) + 1 + padding * 2 / cellSize > atlas.Size)
            {
                return false;
            }

            var masks = Enumerable.Range(0, 4)
                .Select(rotation => TextureMaskBuilder.Build(patch, scale, cellSize, gutter, rotation, cancellation)).ToArray();
            if (masks.Any(mask => mask.Spans.Length == 0))
            {
                return false;
            }

            var maximumBottom = Math.Min(atlas.Size, atlas.UsedHeight + masks.Min(mask => mask.Height));
            var placement = Find(atlas, masks, maximumBottom, session, ref accelerated, cancellation, progress, backend, budget);
            if (placement == null)
            {
                return false;
            }

            var mask = masks[placement.QuarterTurns];
            atlas.Place(mask, placement.X, placement.Y);
            patch.QuarterTurns = placement.QuarterTurns;
            var rotated = placement.QuarterTurns % 2 != 0;
            var x = placement.X * cellSize + padding;
            var y = placement.Y * cellSize + padding;
            patch.AtlasBounds = new SKRect(x, y,
                (float)(x + (rotated ? patch.Bounds.Height : patch.Bounds.Width) * scale),
                (float)(y + (rotated ? patch.Bounds.Width : patch.Bounds.Height) * scale));
        }

        return true;
    }

    private TextureMaskPlacement? Find(TextureAtlasOccupancy atlas, TextureMask[] masks, int maximumBottom,
        ITexturePlacementSession? session, ref bool accelerated, CancellationToken cancellation, Action<string>? progress,
        ComputeBackend backend, TexturePackingBudget? budget)
    {
        // Search bottom edges in order. Both backends spend the same candidate
        // budget and stop at the same band, preserving deterministic layouts.
        for (var first = masks.Min(mask => mask.Height); first <= maximumBottom; first += 32)
        {
            cancellation.ThrowIfCancellationRequested();
            var last = Math.Min(first + 31, maximumBottom);
            if (budget != null && !budget.TrySpend((long)atlas.Size * (last - first + 1) * 4))
            {
                return null;
            }

            TextureMaskPlacement? placement;
            if (accelerated && session != null)
            {
                try
                {
                    placement = session.Find(atlas, masks, last, cancellation, first);
                    if (placement != null && !atlas.CanPlace(masks[placement.QuarterTurns], placement.X, placement.Y))
                    {
                        throw new TextureAccelerationException("Metal returned an overlapping placement.");
                    }

                    if (placement != null)
                    {
                        return placement;
                    }

                    continue;
                }
                catch (TextureAccelerationException error) when (backend == ComputeBackend.Auto)
                {
                    accelerated = false;
                    progress?.Invoke($"Metal gap search unavailable; continuing on CPU: {error.Message}");
                }
            }

            placement = TextureMaskSearch.Find(atlas, masks, last, cancellation, first);
            if (placement != null)
            {
                return placement;
            }
        }

        return null;
    }

    private ITexturePlacementSession? Open(int size, ComputeBackend backend, CancellationToken cancellation, Action<string>? progress)
    {
        if (backend == ComputeBackend.Cpu)
        {
            return null;
        }

        foreach (var accelerator in accelerators)
        {
            try
            {
                var session = accelerator.Open(size, cancellation);
                return compute == null ? session : new ObservedTexturePlacementSession(session, compute, trace);
            }
            catch (TextureAccelerationException error) when (backend == ComputeBackend.Auto)
            {
                progress?.Invoke($"Metal gap search unavailable; using CPU: {error.Message}");
            }
        }

        if (backend == ComputeBackend.Metal)
        {
            throw new TextureAccelerationException("Metal packing was requested but no accelerator is available.");
        }

        return null;
    }

    private double ScaleLimit(IReadOnlyList<TexturePatch> patches, int size, int gutter, int cellSize)
    {
        var area = 0.0;
        var largest = 0.0;
        foreach (var patch in patches)
        {
            largest = Math.Max(largest, Math.Max(patch.Bounds.Width, patch.Bounds.Height));
            foreach (var face in patch.Triangles)
            {
                var a = patch.Coordinates[face[0]];
                var b = patch.Coordinates[face[1]];
                var c = patch.Coordinates[face[2]];
                area += Math.Abs((b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0])) * .5;
            }
        }

        var available = (size / cellSize - 1 - 2 * (int)Math.Ceiling((double)gutter / cellSize)) * cellSize;
        return Math.Min(available / Math.Max(largest, 1e-12), Math.Sqrt((double)size * size / Math.Max(area, 1e-12)));
    }

    private void Restore(IReadOnlyList<TexturePatch> patches, TexturePatchPlacement[] best)
    {
        for (var index = 0; index < patches.Count; index++)
        {
            patches[index].AtlasBounds = best[index].Bounds;
            patches[index].QuarterTurns = best[index].QuarterTurns;
        }
    }

    private TexturePatchPlacement[] Capture(IReadOnlyList<TexturePatch> patches)
    {
        return patches.Select(patch => new TexturePatchPlacement(patch.AtlasBounds, patch.QuarterTurns)).ToArray();
    }
}
