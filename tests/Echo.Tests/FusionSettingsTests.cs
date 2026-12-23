using Echo.Fusion;
using Echo.Geometry;
using Echo.Infrastructure;
using Echo.Meshing.Volumes;
using Echo.Models;
using Echo.Storage.Artifacts;
using Echo.Storage.Resources;

namespace Echo.Tests;

public sealed class FusionSettingsTests
{
    private readonly IJsonCodec json;
    private readonly IFusionResourcePlanner resourcePlanner;

    public FusionSettingsTests(IJsonCodec json, IFusionResourcePlanner resourcePlanner)
    {
        this.json = json;
        this.resourcePlanner = resourcePlanner;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Automatic GPS trims preserve grid spacing only for small removals", () =>
        {
            var settings = new Settings { GpsPolygons = [new GpsPolygon()] };
            Check(FusionExclusions.PreserveGrid(settings, 2_000_000_000, 1_800_000_000), "Boundary trim changed spacing");
            Check(!FusionExclusions.PreserveGrid(settings, 100, 89), "A substantial crop must plan on its own coverage");
            settings.ExclusionRegions = [new ExclusionRegion { Enabled = true }];
            Check(!FusionExclusions.PreserveGrid(settings, 100, 99), "Other crop shapes must retain their own planning");
            settings.ExclusionRegions.Clear();
            settings.FusionVoxelSize = .1;
            Check(!FusionExclusions.PreserveGrid(settings, 100, 99), "Explicit spacing must retain the smaller grid");
            settings.FusionVoxelSize = 0;
            settings.GpsPolygons = null;
            Check(!FusionExclusions.PreserveGrid(settings, 100, 99), "Missing GPS polygons must leave planning unchanged");
        });

        tests.Run("Locally supported fusion spends fewer grid cells on uncertain distant rays", () =>
        {
            var fixture = new FusionFixture();
            var settings = fixture.Project.Settings;
            settings.FusionVoxelSize = .125;
            settings.CloudDepthTolerance = .01;
            var plan = new FusionResourcePlan(25600000, 100000);
            fixture.Cloud.Samples.Clear();
            fixture.Cloud.Samples.Add(new DenseSample(0, 0, 100, 0, 0, 0, 0, 1));
            fixture.Views.Clear();
            for (var index = 0; index < fixture.Maps.Count; index++)
            {
                var photo = fixture.Project.Images[index];
                photo.FocalPixels = 800;
                fixture.Views.Add(new DepthView(photo, fixture.Scene.Cameras[index], fixture.Maps[index]));
            }

            var standard = FusionGridBuilder.Build(fixture.Views, fixture.Cloud, settings, plan, default);
            var local = FusionGridBuilder.Build(fixture.Views, fixture.Cloud, settings, plan, default, requireLocalSupport: true);
            Check(local.Keys.Count > 0 && local.Keys.Count < standard.Keys.Count, "Distant rays have a narrower candidate band");
            Check(local.VoxelSize == standard.VoxelSize && settings.CloudDepthTolerance == .01,
                "Candidate planning preserves the requested scale and observation tolerance");
        });

        tests.Run("Automatic fusion scales candidate capacity with its working-memory budget", () =>
        {
            var previousCapacity = 0;
            foreach (var megabytes in new[] { 32768, 65536, 131072 })
            {
                var settings = new Settings { FusionMemoryBudgetMb = megabytes };
                var automatic = resourcePlanner.Plan(settings);
                Check(automatic.MaximumGridSamples * 256L == automatic.MemoryBudgetBytes && !automatic.WorkloadLimited,
                    "Automatic resolution must use the memory-based limit instead of a fixed workload ceiling");
                Check(automatic.MaximumGridSamples > previousCapacity,
                    "Larger working-memory budgets must allow more geometric detail");
                previousCapacity = automatic.MaximumGridSamples;
                Check(automatic.MemoryBudgetBytes == megabytes * 1024L * 1024,
                    "Integration retains its requested memory budget");
                settings.FusionVoxelSize = .1;
                var explicitPlan = resourcePlanner.Plan(settings);
                Check(explicitPlan.MaximumGridSamples * 256L == explicitPlan.MemoryBudgetBytes && !explicitPlan.WorkloadLimited,
                    "An explicit resolution must retain the memory-based limit");
                Check(explicitPlan == automatic, "Automatic and explicit spacing must share the same resource allowance");
            }

            var small = resourcePlanner.Plan(new Settings { FusionMemoryBudgetMb = 256 });
            Check(small.MaximumGridSamples == 256 * 1024 * 1024 / 256 && !small.WorkloadLimited,
                "Automatic processing never exceeds a smaller memory allowance");
        });
        tests.Run("Automatic fusion tries an intermediate resolution before doubling voxel spacing", () =>
        {
            var fixture = new FusionFixture();
            var generous = new FusionResourcePlan(25600000, 100000);
            var requested = FusionGridBuilder.Build(fixture.Views, fixture.Cloud, fixture.Project.Settings, generous, default);
            fixture.Project.Settings.FusionVoxelSize = requested.VoxelSize * Math.Sqrt(2);
            var intermediate = FusionGridBuilder.Build(fixture.Views, fixture.Cloud, fixture.Project.Settings, generous, default);
            Check(intermediate.Keys.Count < requested.Keys.Count, "The fixture must require less capacity at the intermediate spacing");

            fixture.Project.Settings.FusionVoxelSize = 0;
            var limited = new FusionResourcePlan(intermediate.Keys.Count * 256L, checked((int)intermediate.Keys.Count));
            var automatic = FusionGridBuilder.Build(fixture.Views, fixture.Cloud, fixture.Project.Settings, limited, default);
            Check(automatic.VoxelSize == intermediate.VoxelSize && automatic.VoxelSize < requested.VoxelSize * 2,
                "Automatic planning skipped a finer resolution that fits its budget");
            Check(automatic.Keys.Count <= limited.MaximumGridSamples, "Finer automatic spacing exceeded the working-memory allowance");
        });
        tests.Run("Fusion shares the run budget without overriding smaller explicit limits", () =>
        {
            const long megabyte = 1024 * 1024;
            foreach (var requested in new[] { 0, 4096 })
            {
                var plan = resourcePlanner.Plan(new Settings { FusionMemoryBudgetMb = requested }, 512 * megabyte);
                Check(plan.MemoryBudgetBytes == 512 * megabyte, "Fusion independently claimed memory reserved by the run");
                Check(plan.MaximumGridSamples * 256L == plan.MemoryBudgetBytes, "Candidate planning exceeded the shared budget");
            }

            var limited = resourcePlanner.Plan(new Settings { FusionMemoryBudgetMb = 256 }, 512 * megabyte);
            Check(limited.MemoryBudgetBytes == 256 * megabyte, "An explicit smaller fusion budget was ignored");
        });
        tests.Run("Explicit fusion budgets support 16, 32 and 64 GiB without automatic clamping", () =>
        {
            foreach (var megabytes in new[] { 16384, 32768, 65536 })
            {
                var plan = FusionMemoryBudget.Resolve(megabytes, 64L * 1024 * 1024 * 1024);
                Check(plan.MemoryBudgetBytes == megabytes * 1024L * 1024, "The requested working budget is respected");
                Check(plan.MaximumGridSamples * 256L == plan.MemoryBudgetBytes, "The sample limit uses the explicit budget");
            }
        });
        tests.Run("Fusion preserves exact voxel spacing independently of the detail multiplier", () =>
        {
            var fixture = new FusionFixture();
            fixture.Project.Settings.FusionVoxelSize = .25;
            fixture.Project.Settings.FusionDetailMultiplier = 16;
            var grid = FusionGridBuilder.Build(fixture.Views, fixture.Cloud, fixture.Project.Settings,
                new FusionResourcePlan(25600000, 100000), default);
            Check(grid.VoxelSize == .25 && grid.RequestedVoxelSize == .25, "Explicit spacing overrides automatic resolution");
        });
        tests.Run("Fusion stops at an insufficient budget unless coarsening is explicitly enabled", () =>
        {
            var fixture = new FusionFixture();
            var resources = new FusionResourcePlan(256000, 1000);
            fixture.Project.Settings.FusionVoxelSize = .125;
            try
            {
                FusionGridBuilder.Build(fixture.Views, fixture.Cloud, fixture.Project.Settings, resources, default);
                throw new InvalidOperationException("The default must not silently reduce detail");
            }
            catch (EchoException exception)
            {
                Check(exception.Message.Contains("Resolution was not reduced") && exception.Message.Contains("FusionMemoryBudgetMb"),
                    "The failure explains what happened and how to resolve it");
            }

            fixture.Project.Settings.FusionAllowCoarserResolution = true;
            var messages = new List<string>();
            var grid = FusionGridBuilder.Build(fixture.Views, fixture.Cloud, fixture.Project.Settings, resources, default, messages.Add);
            Check(grid.VoxelSize > grid.RequestedVoxelSize && grid.Keys.Count <= resources.MaximumGridSamples,
                "The explicit fallback retains complete coverage within the budget");
            Check(messages.Any(message => message.Contains("Coarser resolution is enabled")), "Every fallback is visible in progress logs");
        });
        tests.Run("Automatic fusion respects the 2.5 cm floor and explicit spacing remains exact", () =>
        {
            var fixture = new FusionFixture();
            fixture.Cloud.Samples.Clear();
            fixture.Cloud.Samples.Add(new DenseSample(-.25f, 0, 10, 0, 0, 0, 0, 1));
            fixture.Views.Clear();
            for (var index = 0; index < fixture.Project.Images.Count; index++)
            {
                var photo = fixture.Project.Images[index];
                photo.FocalPixels = 6400;
                fixture.Views.Add(new DepthView(photo, fixture.Scene.Cameras[index], fixture.Maps[index]));
            }

            fixture.Project.Settings.FusionDetailMultiplier = 16;
            var resources = new FusionResourcePlan(25600000, 100000);
            foreach (var target in new[] { 0, .025, .1, .5 })
            {
                fixture.Project.Settings.FusionVoxelSize = target;
                fixture.Project.Settings.Validate();
                var grid = FusionGridBuilder.Build(fixture.Views, fixture.Cloud, fixture.Project.Settings, resources, default);
                var expected = target == 0 ? .025 : target;
                Check(grid.RequestedVoxelSize == expected && grid.VoxelSize == expected, "Fusion did not respect the target or minimum spacing");
            }

            fixture.Project.Settings.FusionVoxelSize = .024999;
            try
            {
                FusionGridBuilder.Build(fixture.Views, fixture.Cloud, fixture.Project.Settings, resources, default);
                throw new InvalidOperationException("Grid planning accepted voxels below 2.5 cm");
            }
            catch (ArgumentOutOfRangeException)
            {
            }
        });
        tests.Run("Automatic paged fusion obeys its candidate budget before integration", () =>
        {
            var fixture = new FusionFixture();
            var directory = Path.Combine(Path.GetTempPath(), "echo-fusion-budget-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                using var data = new Echo.Storage.Artifacts.BulkDataSession(65536, 0);
                var work = new Echo.Storage.Resources.WorkBuffers(data, directory);
                var grid = FusionGridBuilder.Build(fixture.Views, fixture.Cloud, fixture.Project.Settings,
                    new FusionResourcePlan(256000, 1000), default, work: work);
                Check(grid.Keys.Count <= 1000 && grid.VoxelSize > grid.RequestedVoxelSize, "Paged storage bypassed the automatic voxel budget");
                foreach (var target in new[] { .1, .5 })
                {
                    fixture.Project.Settings.FusionVoxelSize = target;
                    var exact = FusionGridBuilder.Build(fixture.Views, fixture.Cloud, fixture.Project.Settings,
                        new FusionResourcePlan(256000, 1000), default, work: work);
                    Check(exact.VoxelSize == target, "Explicit centimetre targets must not be silently changed");
                }
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        });
        tests.Run("Fusion resource settings round trip and reject invalid budgets and spacing", () =>
        {
            var original = new Settings { FusionMemoryBudgetMb = 32768, FusionVoxelSize = .05, FusionAllowCoarserResolution = true };
            var restored = json.Clone(original);
            restored.Validate();
            Check(restored.FusionMemoryBudgetMb == 32768 && restored.FusionVoxelSize == .05 && restored.FusionAllowCoarserResolution,
                "CLI settings preserve memory, resolution and fallback policy");
            foreach (var megabytes in new[] { -1, 1, 63, 524288 })
            {
                Invalid(new Settings { FusionMemoryBudgetMb = megabytes });
            }

            foreach (var spacing in new[] { -1, .001, .024999, double.NaN, double.PositiveInfinity })
            {
                Invalid(new Settings { FusionVoxelSize = spacing });
            }
        });
    }

    private void Invalid(Settings settings)
    {
        try
        {
            settings.Validate();
        }
        catch (EchoException)
        {
            return;
        }

        throw new InvalidOperationException("Invalid fusion settings were accepted");
    }
}
