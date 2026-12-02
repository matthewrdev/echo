// Same conservative float predicate as epipolar_candidates. Only integer
// reduction and buffer layout differ; the CPU still verifies every contender.
kernel void epipolar_partial_counts(device const float4* matches [[buffer(0)]], device const float* matrices [[buffer(1)]],
    device int* partialCounts [[buffer(2)]], constant int* p [[buffer(8)]],
    uint lane [[thread_index_in_threadgroup]], uint group [[threadgroup_position_in_grid]]) {
    uint hypothesis = group / p[3], tile = group % p[3];
    int count = 0;
    for (uint matchIndex = tile * 1024 + lane; matchIndex < min(uint(p[0]), (tile + 1) * 1024); matchIndex += 256) {
        float4 m = matches[matchIndex];
        device const float* f = matrices + hypothesis * 9;
        float3 forward = float3(f[0] * m.x + f[1] * m.y + f[2], f[3] * m.x + f[4] * m.y + f[5], f[6] * m.x + f[7] * m.y + f[8]);
        float2 reverse = float2(f[0] * m.z + f[3] * m.w + f[6], f[1] * m.z + f[4] * m.w + f[7]);
        float numerator = dot(float3(m.zw, 1), forward), denominator = dot(forward.xy, forward.xy) + dot(reverse, reverse);
        float scale = abs(m.z) * (abs(f[0] * m.x) + abs(f[1] * m.y) + abs(f[2]))
            + abs(m.w) * (abs(f[3] * m.x) + abs(f[4] * m.y) + abs(f[5]))
            + abs(f[6] * m.x) + abs(f[7] * m.y) + abs(f[8]);
        // Conservative ranking only. Every competitive hypothesis is rescored in
        // double on the CPU before it may change RANSAC's consensus or stop rule.
        float guard = max(1e-12f, scale * 1e-4f);
        count += !isfinite(numerator) || !isfinite(denominator)
            || abs(numerator) <= as_type<float>(p[2]) * sqrt(max(0.0f, denominator)) * 1.001f + guard;
    }
    threadgroup int partial[256];
    partial[lane] = count;
    threadgroup_barrier(mem_flags::mem_threadgroup);
    for (uint stride = 128; stride > 0; stride >>= 1) {
        if (lane < stride) partial[lane] += partial[lane + stride];
        threadgroup_barrier(mem_flags::mem_threadgroup);
    }
    if (lane == 0) partialCounts[group] = partial[0];
}
kernel void epipolar_reduce_counts(device const int* partialCounts [[buffer(2)]], device int* counts [[buffer(3)]],
    constant int* p [[buffer(8)]], uint lane [[thread_index_in_threadgroup]], uint hypothesis [[threadgroup_position_in_grid]]) {
    threadgroup int partial[256];
    int count = 0;
    for (int tile = lane; tile < p[3]; tile += 256) count += partialCounts[hypothesis * p[3] + tile];
    partial[lane] = count;
    threadgroup_barrier(mem_flags::mem_threadgroup);
    for (uint stride = 128; stride > 0; stride >>= 1) {
        if (lane < stride) partial[lane] += partial[lane + stride];
        threadgroup_barrier(mem_flags::mem_threadgroup);
    }
    if (lane == 0) counts[hypothesis] = partial[0];
}
