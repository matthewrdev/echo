// Reduce validated rows without modifying stereo_cost arithmetic. Preserve the
// first minimum and its original float neighbours for double interpolation.
// A bit per plane says which projections the host must check for ambiguity.
kernel void stereo_summary(
    device const uint* costs [[buffer(0)]],
    device uint* summaries [[buffer(1)]],
    device atomic_uint* fallback [[buffer(2)]],
    constant uint& planes [[buffer(3)]],
    uint pixel [[thread_position_in_grid]])
{
    device const uint* row = costs + pixel * planes;
    uint words = (planes + 31) / 32;
    device uint* output = summaries + pixel * (4 + words);
    const uint infinity = 0x7f800000u;
    uint minimum = infinity;
    uint winner = 0;
    for (uint plane = 0; plane < planes; ++plane)
    {
        // Unsigned order is exact for nonnegative costs, including subnormals.
        uint bits = row[plane];
        if (bits == 0x80000000u) bits = 0;
        if (bits > as_type<uint>(2.0f) && bits != infinity)
        {
            atomic_store_explicit(fallback, 1u, memory_order_relaxed);
            return;
        }
        if (bits < minimum)
        {
            minimum = bits;
            winner = plane;
        }
    }

    output[0] = winner;
    output[1] = winner == 0 ? infinity : row[winner - 1];
    output[2] = row[winner];
    output[3] = winner + 1 == planes ? infinity : row[winner + 1];
    for (uint word = 0; word < words; ++word)
    {
        uint mask = 0;
        if (minimum < as_type<uint>(0.181f))
        {
            uint first = word * 32;
            for (uint plane = first; plane < min(planes, first + 32); ++plane)
            {
                float gap = as_type<float>(row[plane]) - as_type<float>(minimum);
                // The CPU compares promoted floats against the double literal .015.
                // Return the whole batch at the rounding boundary (many float ULPs).
                if (abs(gap - 0.015f) <= 0.0000001f)
                {
                    atomic_store_explicit(fallback, 1u, memory_order_relaxed);
                    return;
                }
                if (plane != winner && gap < 0.015f) mask |= 1u << (plane - first);
            }
        }
        output[4 + word] = mask;
    }
}
