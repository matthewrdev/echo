namespace Echo.Simplification;

internal readonly record struct CandidateHeapEntry(
    double Priority,
    int Handle);
