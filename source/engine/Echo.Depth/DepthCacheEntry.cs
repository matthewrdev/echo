using System.Diagnostics.CodeAnalysis;

namespace Echo.Depth;

internal sealed class DepthCacheEntry<TKey, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] TValue>
{
    public DepthCacheEntry(TKey key, Func<TValue> prepare)
    {
        Key = key;
        Image = new Lazy<TValue>(prepare);
        IdleNode = new LinkedListNode<DepthCacheEntry<TKey, TValue>>(this);
    }

    public TKey Key
    {
        get;
    }
    public Lazy<TValue> Image
    {
        get;
    }
    public LinkedListNode<DepthCacheEntry<TKey, TValue>> IdleNode
    {
        get;
    }
    public int Users
    {
        get; set;
    }
}
