/// Exact integer edge incidence for LOD boundary preservation.
// Slots store an index into immutable triangle connectivity, never an unpublished
// pair of vertex IDs. A successful atomic claim is immediately safe to compare.
// This changes execution only; boundary flags match the CPU algorithm exactly.
inline uint2 lod_edge(device const uint* triangles, uint edge) {
    uint face = edge / 3;
    uint corner = edge % 3;
    uint a = triangles[face * 3 + corner];
    uint b = triangles[face * 3 + (corner + 1) % 3];
    return uint2(min(a, b), max(a, b));
}

kernel void lod_boundary_clear(device atomic_uint* owners [[buffer(1)]],
    device atomic_uint* counts [[buffer(2)]], device atomic_uint* locked [[buffer(3)]],
    constant int* p [[buffer(8)]], uint id [[thread_position_in_grid]]) {
    if (id < uint(p[1])) {
        atomic_store_explicit(owners + id, 0u, memory_order_relaxed);
        atomic_store_explicit(counts + id, 0u, memory_order_relaxed);
    }
    if (id < uint(p[2])) atomic_store_explicit(locked + id, 0u, memory_order_relaxed);
}

kernel void lod_boundary_count(device const uint* triangles [[buffer(0)]],
    device atomic_uint* owners [[buffer(1)]], device atomic_uint* counts [[buffer(2)]],
    constant int* p [[buffer(8)]], uint id [[thread_position_in_grid]]) {
    if (id >= uint(p[0]) * 3) return;
    uint2 edge = lod_edge(triangles, id);
    uint hash = edge.x * 0x9e3779b9u + edge.y;
    hash ^= hash >> 16;
    hash *= 0x85ebca6bu;
    hash ^= hash >> 13;
    uint mask = uint(p[1]) - 1;
    uint slot = hash & mask;
    for (uint probe = 0; probe < uint(p[1]); probe++) {
        uint owner = 0;
        bool claimed = atomic_compare_exchange_weak_explicit(owners + slot, &owner, id + 1,
            memory_order_relaxed, memory_order_relaxed);
        // A weak CAS may fail spuriously with an empty slot. Retry the same slot
        // so equal edges cannot be inserted in two different buckets.
        if (!claimed && owner == 0) { probe--; continue; }
        if (claimed || all(lod_edge(triangles, owner - 1) == edge)) {
            atomic_fetch_add_explicit(counts + slot, 1u, memory_order_relaxed);
            return;
        }
        slot = (slot + 1) & mask;
    }
}

kernel void lod_boundary_mark(device const uint* triangles [[buffer(0)]],
    device atomic_uint* owners [[buffer(1)]], device atomic_uint* counts [[buffer(2)]],
    device atomic_uint* locked [[buffer(3)]], constant int* p [[buffer(8)]],
    uint id [[thread_position_in_grid]]) {
    if (id >= uint(p[1])) return;
    uint count = atomic_load_explicit(counts + id, memory_order_relaxed);
    if (count == 0 || count == 2) return;
    uint owner = atomic_load_explicit(owners + id, memory_order_relaxed);
    uint2 edge = lod_edge(triangles, owner - 1);
    atomic_store_explicit(locked + edge.x, 1u, memory_order_relaxed);
    atomic_store_explicit(locked + edge.y, 1u, memory_order_relaxed);
}
