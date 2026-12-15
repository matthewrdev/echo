namespace Echo.Simplification;

internal sealed class RecoveryValidation
{
    public RecoveryValidation(IReadOnlyList<bool> unchanged, int workers)
    {
        Unchanged = unchanged;
        Workers = workers;
    }

    public IReadOnlyList<bool> Unchanged
    {
        get;
    }
    public int Workers
    {
        get;
    }
    public bool Intersects { get; set; } = true;
}
