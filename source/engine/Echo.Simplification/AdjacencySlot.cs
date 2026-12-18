namespace Echo.Simplification;

// Unlinked slots reuse Next for the free list. Only live slots need a predecessor.
internal readonly record struct AdjacencySlot(
    int Face,
    int Next,
    int Previous);
