namespace Echo.Resources;

public sealed record ResourceHardware(long MemoryBytes, int Processors, int PerformanceCores, int EfficiencyCores,
    long AcceleratorBytes, long MaximumBufferBytes, bool UnifiedMemory);
