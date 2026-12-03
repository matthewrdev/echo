using Echo.Imaging;

namespace Echo.Depth;

internal sealed class DepthImageLevel
{
    public DepthImageLevel(DepthImageLevelKey key, Func<GrayscaleImage> prepare)
    {
        Key = key;
        Image = new Lazy<GrayscaleImage>(prepare);
        IdleNode = new LinkedListNode<DepthImageLevel>(this);
    }

    public DepthImageLevelKey Key
    {
        get;
    }
    public Lazy<GrayscaleImage> Image
    {
        get;
    }
    public LinkedListNode<DepthImageLevel> IdleNode
    {
        get;
    }
    public int Users
    {
        get; set;
    }
    public long Bytes => Image.IsValueCreated ? (long)Image.Value.Pixels.Length * sizeof(float) : 0;
}
