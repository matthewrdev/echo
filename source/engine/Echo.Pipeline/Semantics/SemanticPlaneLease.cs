using Echo.Models;
using Echo.Storage.Pages;
using Echo.Storage.Resources;

namespace Echo.Pipeline.Semantics;

/// <summary>Stage-local views of paged probability maps. Reservations come from the shared page cache.</summary>
internal sealed class SemanticPlaneLease : IDisposable
{
    private readonly PageMemoryReservation? materials;
    private readonly PageMemoryReservation? sky;

    public SemanticPlaneLease(IReadOnlyDictionary<string, SemanticMap> source, WorkBuffers? work,
        CancellationToken cancellation, bool vegetation = false, bool rock = false, bool includeSky = false)
    {
        Maps = source;
        if (source.Count == 0 || work == null || work.Resources?.UnderPressure == true)
        {
            return;
        }

        long materialBytes = 0;
        long skyBytes = 0;
        foreach (var map in source.Values)
        {
            materialBytes += PagedBytes(map.VegetationSamples, vegetation) + PagedBytes(map.RockSamples, rock);
            skyBytes += PagedBytes(map.SkySamples, includeSky);
        }

        try
        {
            // Keep cloud labelling fast even when there is no space left for sky masks.
            materials = materialBytes > 0 ? work.TryReserveMemory(materialBytes) : null;
            sky = skyBytes > 0 ? work.TryReserveMemory(skyBytes) : null;
            if (materials == null && sky == null)
            {
                return;
            }

            var bytes = (materials == null ? 0 : materialBytes) + (sky == null ? 0 : skyBytes);
            work.Resources?.Measure("Resident semantic planes", bytes, "bytes");
            var maps = new Dictionary<string, SemanticMap>(source.Count, StringComparer.Ordinal);
            foreach (var pair in source)
            {
                cancellation.ThrowIfCancellationRequested();
                var map = pair.Value;
                maps.Add(pair.Key, new SemanticMap
                {
                    ImageId = map.ImageId,
                    Width = map.Width,
                    Height = map.Height,
                    VegetationSamples = Load(map.VegetationSamples, materials != null && vegetation),
                    RockSamples = Load(map.RockSamples, materials != null && rock),
                    SkySamples = Load(map.SkySamples, sky != null)
                });
            }

            Maps = maps;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public IReadOnlyDictionary<string, SemanticMap> Maps
    {
        get;
    }

    public void Dispose()
    {
        sky?.Dispose();
        materials?.Dispose();
    }

    private long PagedBytes(IReadOnlyList<byte> plane, bool requested)
        => requested && plane is PagedList<byte> ? plane.Count : 0;

    private IReadOnlyList<byte> Load(IReadOnlyList<byte> plane, bool requested)
    {
        if (!requested || plane is not PagedList<byte> paged)
        {
            return plane;
        }

        var bytes = new byte[paged.Count];
        paged.ReadEncodedRecords(0, bytes);
        return bytes;
    }
}
