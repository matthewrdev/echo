# Echo.Meshing

Extracts a surface from the fused volume and prepares it for texture transfer. Feature folders cover volume extraction, topology, repair, visibility and photograph selection.

## Main classes

- [MeshBuilder.Extract / TetrahedralSurface](MeshBuilder.cs) — extract the volume zero crossing with [marching tetrahedra](Volumes/TetrahedralSurface.cs).
- [SurfaceHoleRepair](Repair/SurfaceHoleRepair.cs) — repair observed boundaries subject to geometric and depth support.
- [SurfaceVisibilityFilter](Visibility/SurfaceVisibilityFilter.cs) — remove triangles contradicted by camera/depth evidence.
- [SurfaceIslandTrimmer](Repair/SurfaceIslandTrimmer.cs) — retain configured connected surface components.
- [MeshBuilder.AssignCameras](MeshBuilder.cs) — select supporting source photographs for texture transfer.
