using Echo.Compute;
using Echo.Matching;
using Echo.Mobile;
using Echo.Models;
using Echo.Resources;

namespace Echo.Tests;

public sealed class ResourcePlannerTests
{
    private readonly IProcessingResourcePlanner planner;
    private readonly IComputeService compute;

    public ResourcePlannerTests(IProcessingResourcePlanner planner, IComputeService compute)
    {
        this.planner = planner;
        this.compute = compute;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Descriptor batches share session memory, respect separate buffers and cover partial tiles", () =>
        {
            const int rowBytes = 2 * 16 * 24;
            Check(new DescriptorBatchPlan(16, 100000000, 0, long.MaxValue, int.MaxValue, 1).Rows == 0,
                "Reject rows that overflow the batch byte count");
            var shared = new DescriptorBatchPlan(51, 19, 128, 2 * (128 + 2 * rowBytes), 4096, 2);
            Check(shared == new DescriptorBatchPlan(32, 128 + 2 * rowBytes), "Spend only one session's share");
            Check(new DescriptorBatchPlan(51, 19, 128, 128 + rowBytes, 4096, 2).Rows == 16, "Borrow both slots for one row");
            Check(new DescriptorBatchPlan(51, 19, 128, 128 + rowBytes - 1, 4096, 2).Rows == 0, "Reject oversized row");
            Check(new DescriptorBatchPlan(51, 19, 128, 100000, 512, 2).Rows == 16, "Respect float4 buffer cap");
            Check(new DescriptorBatchPlan(51, 19, 128, 100000, 511, 2).Rows == 0, "Minimum tile must fit");
            Check(new DescriptorBatchPlan(6001, 6000, 7000000, 1L << 30, int.MaxValue, 2).Rows == 6001,
                "A roomy session should include the entire tail");
        });

        tests.Run("Shared resource sizing honours nested CPU work, batch costs and item tails", () =>
        {
            var request = new ResourceRequest("fixture", 500, 100, 10, 2, 8, 256);
            var grant = ResourceSizing.Plan(request, 6, 2700);
            Check(grant == new ResourceAllocation(3, 100, 6, 2700), "Incorrect nested batch cost");
            Check(ResourceSizing.Plan(request, 1, 2700) == default, "Nested job escaped CPU limit");
            Check(ResourceSizing.Plan(request, 6, 107) == default, "One item cannot fit");
            Check(ResourceSizing.Plan(request with
            {
                Items = 2
            }, 6, 2700).Workers == 2, "Empty workers admitted");
            Check(ResourceSizing.Plan(request with
            {
                Items = 0
            }, 6, 2700) == default, "Empty task reserved memory");
            var cached = request with
            {
                SharedBytes = 300
            };
            Check(ResourceSizing.Plan(cached, 6, 3000) == new ResourceAllocation(3, 100, 6, 3000),
                "Shared cache should be charged once across all workers");
            Check(ResourceSizing.Plan(cached, 6, 407) == default, "Shared cache displaced the last item");
            var large = new ResourceRequest("large", long.MaxValue, long.MaxValue, BytesPerItem: 1);
            Check(ResourceSizing.Plan(large, 128, long.MaxValue) == default, "Cost overflow escaped admission");
        });
        tests.Run("Sibling tasks share the same processing stage and return capacity exactly once", () =>
        {
            var plan = planner.Plan(new Settings { ProcessingMemoryBudgetMb = 512 });
            using var stage = planner.BeginStage(plan, "mesh", maximumWorkers: 4);
            var grants = new ResourceLease?[32];
            var capacity = stage.WorkerLimit;
            Parallel.For(0, grants.Length, index =>
            {
                Check(ReferenceEquals(planner.Current, stage), "Execution context lost the stage");
                grants[index] = stage.TryAcquire(new ResourceRequest("competing", 1, plan.WorkingBytes / 2), default);
            });
            Check(grants.Count(lease => lease != null) == Math.Min(capacity, 2), "Memory oversubscribed");
            foreach (var lease in grants)
            {
                lease?.Dispose();
                lease?.Dispose();
            }

            Check(stage.AvailableBytes == plan.WorkingBytes && stage.AvailableWorkers == capacity, "Lease leaked");
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            try
            {
                stage.Acquire(new ResourceRequest("cancel", 1, 1), cancelled.Token);
                throw new InvalidOperationException("Cancelled admission succeeded");
            }
            catch (OperationCanceledException)
            {
                Check(stage.AvailableBytes == plan.WorkingBytes, "Cancellation leaked resources");
            }
        });
        tests.Run("Independent resource scopes restore prior limits after failures", () =>
        {
            var plan = planner.Plan(new Settings { ProcessingMemoryBudgetMb = 512 });
            using var first = planner.BeginStage(plan, "fusion");
            using (var second = planner.BeginStage(plan, "mesh", maximumWorkers: 1))
            {
                Check(ReferenceEquals(compute.Resources, second), "Compute uses a separate planner");
                using var worker = second.Acquire(new ResourceRequest("only", 1, 1), default);
                Check(second.TryAcquire(new ResourceRequest("extra", 1, 1), default) == null, "Extra worker admitted");
                Check(first.AvailableBytes == plan.WorkingBytes, "Separate run consumed parent resources");
            }

            Check(ReferenceEquals(compute.Resources, first), "Previous scope was not restored");
        });
        tests.Run("Metal high-water accounting charges slot growth and releases on drain", () =>
        {
            var plan = planner.Plan(new Settings { ProcessingMemoryBudgetMb = 512 });
            using var stage = planner.BeginStage(plan, "mesh");
            var available = stage.AvailableAcceleratorBytes;
            using (var session = compute.Open(ComputeBackend.Auto, default))
            {
                if (session == null)
                {
                    return;
                }

                session.Allocate(0, 4096);
                session.Allocate(0, 128);
                session.Allocate(1, 256);
                Check(stage.AvailableAcceleratorBytes == available - 4352, "Incorrect buffer reuse charge");
                var hostCharge = planner.Hardware.UnifiedMemory ? 4352 : 0;
                Check(stage.AvailableBytes == plan.WorkingBytes - hostCharge, "Unified memory was double counted");
                Check(!stage.TryReserveAccelerator(available), "Device memory was overcommitted");
            }

            Check(stage.AvailableAcceleratorBytes == available, "Metal storage leaked after session disposal");
        });
        tests.Run("Accelerator placement preserves hardware limits and declared fallback modes", () =>
        {
            Check(ResourceSizing.Place(400, 200, 500, 400, false, false).Mode == AcceleratorMode.Resident, "Exact fit");
            Check(ResourceSizing.Place(400, 200, 500, 300, true, false).Mode == AcceleratorMode.Banked, "Multiple banks");
            Check(ResourceSizing.Place(400, 310, 500, 300, true, true).Mode == AcceleratorMode.Tiled, "Oversized map");
            Check(ResourceSizing.Place(400, 200, 399, 300, true, false).Mode == AcceleratorMode.Cpu, "No tiling");
            Check(ResourceSizing.ScratchBudget(0, 0) == 1, "Full volume enabled unlimited paging");
            Check(ResourceSizing.ScratchBudget(0, 1600) == 1500, "Unbounded scratch exceeded the volume");
            Check(ResourceSizing.ScratchBudget(1000, 1600) == 1000, "Manual disk limit ignored");
        });
        tests.Run("Adaptive batches honour latency, pressure and partial tails", () =>
        {
            var batch = new AdaptiveBatch(8192, 2048);
            batch.Observe(2048, TimeSpan.FromMilliseconds(30), false);
            Check(batch.Size == 4096, "Idle capacity ignored");
            batch.Observe(5, TimeSpan.FromMilliseconds(300), false);
            Check(batch.Size == 4096, "Tail biased throughput");
            batch.Observe(4096, TimeSpan.FromMilliseconds(300), false);
            Check(batch.Size == 2048, "Latency limit ignored");
            batch.Observe(2048, TimeSpan.FromMilliseconds(30), true);
            Check(batch.Size == 1024, "Memory pressure ignored");
        });
        tests.Run("Mobile resource policy reacts to changing thermal limits", () =>
        {
            using var pacing = new MobileWorkPacing();
            var plan = planner.PlanMobile(128);
            using var stage = planner.BeginStage(plan, "mobile", pacing: pacing, maximumWorkers: 2);
            var normal = stage.WorkerLimit;
            pacing.SetDuty(50);
            Check(stage.WorkerLimit == 1, "Thermal limit ignored");
            pacing.SetDuty(100);
            Check(stage.WorkerLimit == normal, "Thermal recovery failed");
            Check(stage.AcceleratorBytes <= plan.WorkingBytes, "Mobile budget exceeded");
        });
    }

    private void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
