// Reuse each 128-component point descriptor across a 32x32 block. Each lane
// keeps four independent compensated sums, in the original component order.
// Invalid lanes read a valid row and write infinity for the partial tile.
kernel void descriptor_points(device const float4* left [[buffer(0)]], device const float4* right [[buffer(1)]],
    device float4* leftTiles [[buffer(2)]], device float2* rightTiles [[buffer(7)]],
    constant int* p [[buffer(8)]], uint group [[threadgroup_position_in_grid]], uint lane [[thread_index_in_threadgroup]]) {
    constexpr uint block = 32;
    constexpr uint step = 16;
    uint cols = (p[1] + block - 1) / block;
    uint tileCols = (p[1] + 15) / 16;
    uint firstA = group / cols * block, firstB = group % cols * block;
    uint localA = lane / 16, localB = lane % 16;
    threadgroup float aBlock[step * block], bBlock[step * block], costs[block * block];
    float2 sums[2] = {}, corrections[2] = {};
    for (uint first = 0; first < 128; first += step) {
        if (lane < step * block / 4) {
            uint row = lane / (step / 4), col = lane % (step / 4);
            uint a = min(firstA + row, uint(p[5]) - 1) + p[4], b = min(firstB + row, uint(p[1]) - 1);
            float4 x = left[a * 32 + first / 4 + col], y = right[b * 32 + first / 4 + col];
            #pragma unroll
            for (uint j = 0; j < 4; ++j) {
                aBlock[(4 * col + j) * block + row] = x[j];
                bBlock[(4 * col + j) * block + row] = y[j];
            }
        }
        threadgroup_barrier(mem_flags::mem_threadgroup);
        #pragma unroll 8
        for (uint k = 0; k < step; ++k) {
            float2 y = float2(bBlock[k * block + localB], bBlock[k * block + localB + 16]);
            #pragma unroll
            for (uint row = 0; row < 2; ++row) {
                float2 diff = aBlock[k * block + localA + row * 16] - y;
                float2 value = diff * diff - corrections[row], next = sums[row] + value;
                corrections[row] = (next - sums[row]) - value;
                sums[row] = next;
            }
        }
        threadgroup_barrier(mem_flags::mem_threadgroup);
    }
    #pragma unroll
    for (uint row = 0; row < 2; ++row) {
        #pragma unroll
        for (uint col = 0; col < 2; ++col) {
            uint a = localA + row * 16, b = localB + col * 16;
            costs[a * block + b] = firstA + a < uint(p[5]) && firstB + b < uint(p[1]) ? sums[row][col] : INFINITY;
        }
    }
    threadgroup_barrier(mem_flags::mem_threadgroup);
    if (lane < 64) {
        uint row = lane / block * 16, col = (lane / 16 % 2) * 16, index = lane % 16;
        if (firstA + row >= uint(p[5]) || firstB + col >= uint(p[1])) return;
        float4 l = float4(INFINITY, 0, INFINITY, 0);
        float2 r = float2(INFINITY, 0);
        for (uint j = 0; j < 16; ++j) {
            descriptor_accept(l, costs[(row + index) * block + col + j], firstB + col + j);
            float d = costs[(row + j) * block + col + index];
            if (d < r.x) r = float2(d, firstA + row + j + p[4]);
        }
        uint target = ((firstA + row) / 16 * tileCols + (firstB + col) / 16) * 16 + index;
        leftTiles[target] = l;
        rightTiles[target] = r;
    }
}
