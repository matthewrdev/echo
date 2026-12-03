# Echo.Depth.Metal

Provides the optional Metal stereo-cost backend used by depth estimation. `StereoCost.metal` evaluates normalized 25-sample stereo patches. The C# depth estimator owns search and acceptance decisions.

## Main classes

- [MetalDepthCostAccelerator](MetalDepthCostAccelerator.cs) — prepare source images and open an optional stereo-cost session.
- [MetalDepthCostSession](MetalDepthCostSession.cs) — pack sample/hypothesis batches, dispatch costs and return results to the CPU search.
