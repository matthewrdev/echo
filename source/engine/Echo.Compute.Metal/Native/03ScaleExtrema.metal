/// Conservative SIFT candidate mask. CPU refinement still uses the original
/// threshold and ordered double-precision refinement on the same Gaussian planes.
kernel void scale_extrema(device const float* g0 [[buffer(0)]], device const float* g1 [[buffer(1)]],
    device const float* g2 [[buffer(2)]], device const float* g3 [[buffer(3)]],
    device const float* g4 [[buffer(4)]], device const float* g5 [[buffer(5)]],
    device uchar* candidates [[buffer(6)]], constant int* p [[buffer(8)]], uint id [[thread_position_in_grid]]) {
    int x = id % p[0], y = id / p[0];
    candidates[id] = 0;
    if (x < 5 || x >= p[0] - 5 || y < 5 || y >= p[1] - 5) return;
    float3 centre = float3(g2[id] - g1[id], g3[id] - g2[id], g4[id] - g3[id]);
    bool3 possible = abs(centre) >= 0.0066f;
    if (!any(possible)) return;
    for (int dy = -1; dy <= 1; ++dy) {
        for (int dx = -1; dx <= 1; ++dx) {
            int i = int(id) + dy * p[0] + dx;
            float3 below = float3(g1[i] - g0[i], g2[i] - g1[i], g3[i] - g2[i]);
            float3 above = float3(g3[i] - g2[i], g4[i] - g3[i], g5[i] - g4[i]);
            float3 lo = min(below, above), hi = max(below, above);
            if (dx != 0 || dy != 0) {
                float3 middle = float3(below.yz, above.y);
                lo = min(lo, middle);
                hi = max(hi, middle);
            }
            possible = possible & ((centre > hi) | (centre < lo));
            if (!any(possible)) return;
        }
    }
    candidates[id] = uchar(possible.x) | (uchar(possible.y) << 1) | (uchar(possible.z) << 2);
}
