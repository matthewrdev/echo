using System.Runtime.InteropServices;

namespace Echo.Simplification;

// Four children occupy 48 bytes, matching the scratch codec without tail padding.
[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal readonly record struct CandidateHeapEntry(
    double Priority,
    int Handle);
