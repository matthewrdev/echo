# Echo.SurfaceCompletion

Closes gaps in incomplete surfaces using the bundled PoissonRecon worker. The C# adapter prepares oriented samples and imports the reconstructed output. Meshing controls when the completion step runs.

## Main classes

- [OrientedSurfaceSamples](OrientedSurfaceSamples.cs) — derive oriented point constraints from the measured surface and cameras.
- [PoissonSurfaceReconstructor.Reconstruct](PoissonSurfaceReconstructor.cs) — choose solve resolution and coordinate screened Poisson completion.
- [IPoissonWorker](IPoissonWorker.cs) — run the native solver through the configured process or embedded adapter.
- [PoissonSurfaceCodec](PoissonSurfaceCodec.cs) — transfer oriented samples and reconstructed mesh records.
