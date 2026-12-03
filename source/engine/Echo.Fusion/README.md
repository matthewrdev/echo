# Echo.Fusion

Integrates depth into a signed-distance volume. Resource planning determines how the integration is split into bounded batches.

## Main classes

- [FusionResourcePlanner](Resources/FusionResourcePlanner.cs) — choose integration capacities within the processing budget.
- [FusionGridBuilder](CandidateGrid/FusionGridBuilder.cs) — plan candidate lattice samples around supported depth evidence.
- [DepthFusion.Fuse](DepthFusion.cs) — coordinate bounded batches of signed-distance integration.
- [FusionCpuBlockIntegrator / FusionAccumulator](Integration/FusionCpuBlockIntegrator.cs) — project candidate cells into depth windows and [accumulate](Integration/FusionAccumulator.cs) truncated, uncertainty-weighted distances.
- [FusionIslandTrimmer](Islands/FusionIslandTrimmer.cs) — optionally remove disconnected volume regions.
