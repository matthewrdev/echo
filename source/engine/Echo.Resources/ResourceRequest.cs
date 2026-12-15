namespace Echo.Resources;

/// <summary>Peak scratch per worker includes one batch. A zero item cost describes fixed scratch.</summary>
public readonly record struct ResourceRequest(string Operation, long Items, long FixedBytesPerWorker,
    int MaximumWorkers = int.MaxValue, int ThreadsPerWorker = 1, int BytesPerItem = 0,
    int MaximumBatch = 1, int MinimumItemsPerWorker = 1, long SharedBytes = 0);
