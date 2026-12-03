# Echo.Compute

Selects and manages compute devices for a processing operation. The CPU remains the reference implementation. Accelerated passes use operation-specific contracts and report their backend through tracing.

## Main classes

- [ComputeService](ComputeService.cs) — select a backend and admit sessions under the memory budget.
- [IComputeSession](IComputeSession.cs) — define buffer transfer and kernel execution contracts for processing passes.
- [ObservedComputeSession](ObservedComputeSession.cs) — record execution and transfer telemetry around a device session.
