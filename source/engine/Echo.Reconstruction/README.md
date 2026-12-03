# Echo.Reconstruction

Estimates camera poses and sparse scene geometry from matched image observations. It calls the optimizer to refine those estimates.

## Main classes

- [Reconstructor.Align](Reconstructor.cs) — choose and verify initialization, then refine the camera solution.
- [VisualReconstructor](VisualReconstructor.cs) — seed from image geometry and incrementally register overlapping cameras.
- [CameraRegistrar](CameraRegistrar.cs) — fit camera poses with RANSAC, calibrated DLT and planar candidates.
- [SparseTriangulator](SparseTriangulator.cs) — rebuild sparse points from accepted multi-view observations.
- [SceneGeoreferencer](SceneGeoreferencer.cs) — apply a robust similarity fit to geographic camera priors.
- [BundleAdjuster](../Echo.Optimization/BundleAdjuster.cs) — jointly refine cameras, focal lengths and sparse points.
