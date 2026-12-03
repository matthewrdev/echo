# Echo.Geometry

Holds shared geometry operations and numerical primitives. Reconstruction, meshing and export reuse the same coordinate and camera calculations.

## Main classes

- [CameraGeometry](Cameras/CameraGeometry.cs) — project points, triangulate ray midpoints and recover relative camera poses.
- [FundamentalMatrixEstimator / ImagePairVerifier](PairVerification/FundamentalMatrixEstimator.cs) — fit normalized eight-point models with RANSAC and [verify pair geometry](PairVerification/ImagePairVerifier.cs).
- [SimilarityEstimator.Estimate](Alignment/SimilarityEstimator.cs) — robustly fit scale, rotation and translation using an SVD similarity solve.
- [GeographicCoordinates](Coordinates/GeographicCoordinates.cs) — convert between geographic and local coordinate frames.
- [SurfaceTopologyBuilder](Topology/SurfaceTopologyBuilder.cs) — build shared-vertex and face-neighbour relationships.
