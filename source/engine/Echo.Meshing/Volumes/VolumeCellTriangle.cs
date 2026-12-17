namespace Echo.Meshing.Volumes;

internal readonly record struct VolumeCellTriangle(int A, int B, int C, int Inside, int Outside);
