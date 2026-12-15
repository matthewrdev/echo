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
    float sum = 0, correction = 0;
    if (valid) {
        for (int k = 0; k < p[2]; k++) {
            float d = left[a * p[2] + k] - right[b * p[2] + k];
            float value = d * d - correction, next = sum + value;
            correction = (next - sum) - value;
            sum = next;
        }
    }
    distances[lane] = valid ? sum : INFINITY;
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
