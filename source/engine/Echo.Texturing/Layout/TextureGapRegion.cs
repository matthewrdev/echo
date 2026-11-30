namespace Echo.Texturing.Layout;

internal readonly record struct TextureGapRegion(int X, int Y, int Width, int Height)
{
    public long Area => (long)Width * Height;
}
