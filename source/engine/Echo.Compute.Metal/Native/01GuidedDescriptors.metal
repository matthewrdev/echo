/// Epipolar rejection leaves sparse lanes. Read only surviving descriptors,
/// then publish the same per-tile minima as the dense descriptor kernel.
kernel void guided_descriptor_tiles(device const float* left [[buffer(0)]], device const float* right [[buffer(1)]],
    device float4* leftTiles [[buffer(2)]], device float2* rightTiles [[buffer(7)]],
    device const float4* lines [[buffer(5)]], device const float2* pixels [[buffer(6)]],
    constant int* p [[buffer(8)]], uint group [[threadgroup_position_in_grid]], uint lane [[thread_index_in_threadgroup]]) {
    threadgroup float distances[256];
    uint columns = (p[1] + 15) / 16;
    uint firstA = group / columns * 16 + p[4], firstB = group % columns * 16;
    uint a = firstA + lane / 16, b = firstB + lane % 16;
    bool valid = a < uint(min(p[0], p[4] + p[5])) && b < uint(p[1]);
    if (valid) {
        float4 line = lines[a];
        if (line.w < 1e-15f || abs(dot(line.xy, pixels[b]) + line.z) > line.w) { valid = false; }
    }
    // Compact surviving pairs before the long distance loop. Each result goes
    // back to its original lane, so the two ordered reductions are unchanged.
    threadgroup atomic_uint active;
    threadgroup ushort positions[256];
    if (lane == 0) atomic_store_explicit(&active, 0u, memory_order_relaxed);
    distances[lane] = INFINITY;
    threadgroup_barrier(mem_flags::mem_threadgroup);
    if (valid) {
        uint slot = atomic_fetch_add_explicit(&active, 1u, memory_order_relaxed);
        positions[slot] = ushort(lane);
    }
    threadgroup_barrier(mem_flags::mem_threadgroup);
    if (lane < atomic_load_explicit(&active, memory_order_relaxed)) {
        uint target = positions[lane];
        a = firstA + target / 16;
        b = firstB + target % 16;
        float sum = 0, correction = 0;
        if (p[2] == 128) {
            for (uint k = 0; k < 32; k++) {
                float4 delta = ((device const float4*)left)[a * 32 + k] - ((device const float4*)right)[b * 32 + k];
                #pragma unroll
                for (uint j = 0; j < 4; j++) {
                    float value = delta[j] * delta[j] - correction, next = sum + value;
                    correction = (next - sum) - value;
                    sum = next;
                }
            }
        } else {
            for (int k = 0; k < p[2]; k++) {
                float d = left[a * p[2] + k] - right[b * p[2] + k];
                float value = d * d - correction, next = sum + value;
                correction = (next - sum) - value;
                sum = next;
            }
        }
        distances[target] = sum;
    }
    threadgroup_barrier(mem_flags::mem_threadgroup);
    if (lane < 16) {
        float4 l = float4(INFINITY, 0, INFINITY, 0);
        float2 r = float2(INFINITY, 0);
        for (uint index = 0; index < 16; index++) {
            descriptor_accept(l, distances[lane * 16 + index], firstB + index);
            float d = distances[index * 16 + lane];
            if (d < r.x) { r = float2(d, firstA + index); }
        }
        leftTiles[group * 16 + lane] = l;
        rightTiles[group * 16 + lane] = r;
    }
}
