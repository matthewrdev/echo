namespace Echo.Meshing.Repair;

// Temporary topology only. Loop normals come from the adjacent source face.
internal readonly record struct RepairEdge(int From, int Count, int Halfedge);
