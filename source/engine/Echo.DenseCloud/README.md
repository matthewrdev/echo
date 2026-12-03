# Echo.DenseCloud

Builds dense points from depth maps. It checks agreement across views, retains source information and writes point records under the processing memory budget.

## Main classes

- [CloudBuilder.Build](CloudBuilder.cs) — unproject depth samples, verify cross-view support and retain colour/source information.
- [CloudSupportWorkspace](CloudSupportWorkspace.cs) — batch support checks through the selected compute backend.
- [CloudExecutionPlanner / CloudRowBatch](CloudExecutionPlanner.cs) — bound worker count and [row scratch buffers](CloudRowBatch.cs).
- [CloudBuilder.Write / Read](CloudBuilder.cs) — persist or reopen cloud point records.
