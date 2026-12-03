# Echo.Depth

Estimates depth for aligned photos. It selects neighbours and depth ranges, evaluates stereo costs and filters the resulting samples before later stages consume them.

## Main classes

- [DepthRangeEstimator / DepthNeighbourSelector](DepthRangeEstimator.cs) — bound depth searches and [select supporting cameras](DepthNeighbourSelector.cs).
- [StereoImageFilter.Apply](StereoImageFilter.cs) — smooth source images before stereo sampling.
- [DepthEstimator.Estimate](DepthEstimator.cs) — search coarse-to-fine depth hypotheses using warped patch correlation; filter unsupported results.
- [StereoCostBatch.Calculate](StereoCostBatch.cs) — evaluate two hypotheses with SIMD while preserving scalar accumulation order.
- [CliffDepthRecovery](CliffDepthRecovery.cs) — search again for missing cliff depth where supporting evidence permits.
