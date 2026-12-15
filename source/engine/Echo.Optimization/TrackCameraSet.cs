namespace Echo.Optimization;

internal sealed class TrackCameraSet
{
    private readonly ulong[] words;
    private readonly HashSet<int>? sparse;

    public TrackCameraSet(int cameras, int first)
    {
        // Keep small components bounded even on very large surveys.
        if (cameras > 512)
        {
            sparse = [first];
            words = [];
        }
        else
        {
            words = new ulong[(cameras + 63) / 64];
            words[first >> 6] = 1UL << (first & 63);
        }
    }

    public int Count { get; private set; } = 1;

    public bool Contains(int camera) => sparse?.Contains(camera) ?? (words[camera >> 6] & (1UL << (camera & 63))) != 0;

    public bool Overlaps(TrackCameraSet other)
    {
        if (sparse != null)
        {
            return sparse.Overlaps(other.sparse!);
        }

        for (var i = 0; i < words.Length; i++)
        {
            if ((words[i] & other.words[i]) != 0)
            {
                return true;
            }
        }

        return false;
    }

    public void AddDisjoint(int camera)
    {
        if (sparse != null)
        {
            sparse.Add(camera);
        }
        else
        {
            words[camera >> 6] |= 1UL << (camera & 63);
        }

        Count++;
    }

    public void MergeDisjoint(TrackCameraSet other)
    {
        if (sparse != null)
        {
            sparse.UnionWith(other.sparse!);
        }
        else
        {
            for (var i = 0; i < words.Length; i++)
            {
                words[i] |= other.words[i];
            }
        }

        Count += other.Count;
    }
}
