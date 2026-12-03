# Echo.Optimization

Refines camera poses and sparse 3D points together through bundle adjustment. It minimizes image reprojection error using matched observations. `Matrix3Inverter` provides the small matrix inverse used by the solver.

## Main classes

- [BundleAdjuster.Refine](BundleAdjuster.cs) — assemble robust reprojection constraints and iterate damped camera/point updates.
- [PointBlock / Matrix3Inverter](PointBlock.cs) — retain point constraints and [invert](Matrix3Inverter.cs) their blocks for Schur elimination.
- [IBundleLinearSolver](IBundleLinearSolver.cs) — solve the reduced camera system using [MathNet](ManagedBundleLinearSolver.cs) or [Apple Accelerate](../Echo.Optimization.Accelerate/AccelerateBundleLinearSolver.cs).
