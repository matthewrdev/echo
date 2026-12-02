using System.Numerics;

namespace Echo.Texturing.Layout;

internal sealed class TextureMaskRaster
{
    private readonly ulong[] words;
    private readonly int wordsPerRow;
    private readonly int height;

    public TextureMaskRaster(int width, int height)
    {
        wordsPerRow = checked((int)(((long)width + 63) / 64));
        words = new ulong[checked(wordsPerRow * height)];
        this.height = height;
    }

    public void Add(int row, int start, int end)
    {
        var offset = row * wordsPerRow;
        var first = start / 64;
        var last = (end - 1) / 64;
        var leading = ulong.MaxValue << (start % 64);
        var trailing = ulong.MaxValue >> (63 - (end - 1) % 64);
        if (first == last)
        {
            words[offset + first] |= leading & trailing;
            return;
        }

        words[offset + first] |= leading;
        words.AsSpan(offset + first + 1, last - first - 1).Fill(ulong.MaxValue);
        words[offset + last] |= trailing;
    }

    public List<TextureMaskSpan> Spans(CancellationToken cancellation)
    {
        var spans = new List<TextureMaskSpan>(height);
        for (var row = 0; row < height; row++)
        {
            cancellation.ThrowIfCancellationRequested();
            var start = -1;
            var end = -1;
            for (var word = 0; word < wordsPerRow; word++)
            {
                var occupied = words[row * wordsPerRow + word];
                while (occupied != 0)
                {
                    var first = BitOperations.TrailingZeroCount(occupied);
                    var last = first + BitOperations.TrailingZeroCount(~(occupied >> first));
                    var left = word * 64 + first;
                    if (left != end)
                    {
                        if (start >= 0)
                        {
                            spans.Add(new TextureMaskSpan(row, start, end));
                        }

                        start = left;
                    }

                    end = word * 64 + last;
                    occupied = last == 64 ? 0 : occupied & (ulong.MaxValue << last);
                }
            }

            if (start >= 0)
            {
                spans.Add(new TextureMaskSpan(row, start, end));
            }
        }

        return spans;
    }
}
