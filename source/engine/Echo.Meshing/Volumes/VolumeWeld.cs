namespace Echo.Meshing.Volumes;

internal record struct VolumeWeld(VolumeEdge Edge, int Index, byte Remaining, bool Spilled);
