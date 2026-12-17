using Echo.Models;

namespace Echo.Pipeline.Alignment;

/// <summary>Single-use results from this pass only. Resumed and uncached pairs always use the checkpoint reader.</summary>
internal sealed class GuidedPairCache
{
    private readonly ImagePair?[] pairs;
    private long remaining;

    public GuidedPairCache(int count, long budget)
    {
        pairs = new ImagePair?[count];
        remaining = budget;
    }

    // Each worker owns a different index. The ordered executor joins all of them before consumption.
    public void Retain(int index, ImagePair pair)
    {
        // Allow for both pixel arrays per match. Include list capacity and object overhead.
        var bytes = 512L + pair.Matches.Capacity * (long)IntPtr.Size + pair.Matches.Count * 192L;
        if (Interlocked.Add(ref remaining, -bytes) < 0)
        {
            Interlocked.Add(ref remaining, bytes);
            return;
        }

        pairs[index] = pair;
    }

    public ImagePair? Take(int index)
    {
        var pair = pairs[index];
        pairs[index] = null;
        return pair;
    }
}
