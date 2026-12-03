# Echo.Pipeline

Coordinates processing stages, run state and checkpoint reuse. Stage-specific folders contain artifact readers, writers and orchestration for each step.

## Processing steps

[Processor.Execute](Processor.cs) validates inputs and runs these stages through the requested target:

1. [FeatureStage](Features/FeatureStage.cs) — extract per-image point and line descriptors.
2. [MatchingStage](Matching/MatchingStage.cs) — select image pairs, match descriptors and verify geometry.
3. [AlignmentStage](Alignment/AlignmentStage.cs) — solve cameras and sparse points; recover matches and apply survey control.
4. [DepthStage](DepthEstimation/DepthStage.cs) — estimate, filter and optionally recover per-image depth.
5. [DenseCloudStage](Cloud/DenseCloudStage.cs) — publish depth samples supported by other views.
6. [FusionStage](Fusion/FusionStage.cs) — integrate depth evidence into a signed-distance volume.
7. [MeshStage](Meshes/MeshStage.cs) — extract, simplify, repair and optionally complete or subdivide the surface.
8. [TextureStage](Texture/TextureStage.cs) — prepare UV layout and bake photographic atlases.
9. [ExportStage](Exporting/ExportStage.cs) — write the textured model or LOD tile package.

[RunContext](Runs/RunContext.cs) coordinates resources; [CheckpointStore](Artifacts/CheckpointStore.cs) handles artifact reuse and publication.
