namespace Echo.Resources;

public readonly record struct ResourceAllocation(int Workers, int BatchSize, int Threads, long Bytes);
