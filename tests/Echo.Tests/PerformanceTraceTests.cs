using Echo.Compute;
using Echo.Infrastructure;
using Echo.Models;
using Echo.Pipeline.Runs;
using Echo.Pipeline;
using Echo.Projects;
using Echo.Telemetry;
using Echo.Storage.Journals;

namespace Echo.Tests;

public sealed class PerformanceTraceTests
{
    private readonly IPerformanceTraceExporter exporter;
    private readonly IPerformanceTrace trace;
    private readonly IPerformanceTraceStore traces;
    private readonly IProjectStoreFactory stores;
    private readonly IRunContextFactory contexts;
    private readonly IFileOperations files;
    private readonly IJsonCodec json;
    private readonly IComputeService compute;

    public PerformanceTraceTests(IPerformanceTrace trace, IPerformanceTraceStore traces, IProjectStoreFactory stores,
        IRunContextFactory contexts, IFileOperations files, IJsonCodec json, IComputeService compute, IPerformanceTraceExporter exporter)
    {
        this.exporter = exporter;
        this.trace = trace;
        this.traces = traces;
        this.stores = stores;
        this.contexts = contexts;
        this.files = files;
        this.json = json;
        this.compute = compute;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Resource heartbeats record the reconstruction process priority in the active stage", () => WithProject(store =>
        {
            var run = new RunData { Id = Guid.NewGuid().ToString("N"), StorageVersion = 3, Target = "mesh", Snapshot = store.Load() };
            using (var context = contexts.Create(store, run, default, null))
            {
                context.Start();
                context.BeginOperation("mesh", "Simplifying");
                context.ReportResources();
                context.ReportResources();
                context.Complete();
            }

            var directory = store.PathFor($"runs/{run.Id}");
            var attempt = traces.List(directory).Single();
            var trace = traces.Read(directory, attempt.Id);
            var samples = trace.Measurements.FindAll(value => value.Unit == "priority");
            if (OperatingSystem.IsMacOS())
            {
                var sample = samples.Single();
                Check(sample.Stage == "mesh" && sample.Count == 1, "Heartbeat cadence or stage attribution is wrong");
                var path = Path.Combine(directory, "heartbeat.json");
                exporter.Export(directory, attempt.Id, path, "json");
                using var parsed = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(path));
                var first = parsed.RootElement.GetProperty("prioritySamples")[0];
                if (OperatingSystem.IsMacOSVersionAtLeast(13, 3))
                {
                    var power = parsed.RootElement.GetProperty("powerSamples");
                    Check(power.GetArrayLength() == 1, "Repeated power sample within a heartbeat");
                    var state = power[0].GetProperty("power");
                    Check(state.GetProperty("totalProcessors").GetInt32() > 0, "Missing live processor count");
                    Check(state.GetProperty("thermalState").GetString() != null, "Missing thermal pressure");
                }
                Check(first.GetProperty("highestThreadPriority").GetInt32() == sample.Minimum, "Resource event and trace disagree");
            }
            else
            {
                Check(samples.Count == 0, "Missing scheduler data must not be treated as zero");
            }
        }));
        tests.Run("Power traces preserve AC discharge, missing limits and changes without priority data", () => WithProject(store =>
        {
            var first = new PowerState("AC", "Discharging", 44, -1000, 35, false, "Fair", null, null, null, 8);
            var limited = first with
            {
                Source = "Battery",
                AdapterWatts = null,
                LowPowerMode = true,
                CpuSpeedLimitPercent = 72
            };
            var restored = first with
            {
                BatteryState = "Charging",
                BatteryCurrentMilliamps = 900,
                AdapterWatts = 140,
                CpuSpeedLimitPercent = 100,
                CpuSchedulerLimitPercent = 100,
                AvailableProcessors = 8
            };
            Check(first.CpuLimited == null && limited.CpuLimited == true, "Unknown or partial CPU limits misclassified");
            Check(restored.CpuLimited == false, "Normal CPU limits misclassified");
            Check((restored with
            {
                AvailableProcessors = 6
            }).CpuLimited == true, "Offline cores missed");
            Check((restored with
            {
                CpuSchedulerLimitPercent = 80
            }).CpuLimited == true, "Scheduler limit missed");
            using var session = trace.BeginRun(Guid.NewGuid().ToString("N"), "mesh", PerformanceTraceMode.Summary);
            session.RecordPower("mesh", first);
            session.RecordPower("mesh", limited);
            session.RecordPower("mesh", restored);
            session.Finish(PerformanceStatus.Completed);
            var document = session.Snapshot();
            var summary = document.Summary;
            var directory = store.PathFor($"runs/{summary.RunId}");
            traces.Save(directory, document);
            using (var events = new BinaryJournal<RunEvent>(Path.Combine(directory, "events.bin"), new RunEventRecordCodec()))
            {
                var payload = new Dictionary<string, object?> { ["stage"] = "mesh", ["power"] = PowerEventValues.Encode(first) };
                events.Append(new RunEvent(1, summary.StartedAt.AddSeconds(-1), summary.RunId, "resourceProgress", payload));
                events.Append(new RunEvent(2, summary.StartedAt, summary.RunId, "resourceProgress", payload));
                payload["power"] = PowerEventValues.Encode(limited);
                events.Append(new RunEvent(3, summary.StartedAt, summary.RunId, "resourceProgress", payload));
                payload["power"] = PowerEventValues.Encode(restored);
                events.Append(new RunEvent(4, summary.UpdatedAt, summary.RunId, "resourceProgress", payload));
            }

            var path = Path.Combine(directory, "power.json");
            exporter.Export(directory, summary.Id, path, "json");
            var samples = json.Read<PerformanceTraceDocument>(path).PowerSamples!;
            Check(samples.Count == 3, "Power samples from other attempts leaked");
            Check(samples.Select(sample => sample.Power).SequenceEqual([first, limited, restored]), "Incorrect power state history");
            var html = Path.Combine(directory, "power.html");
            exporter.Export(directory, summary.Id, html, "html");
            Check(File.ReadAllText(html).Contains("power-panel"), "Missing power history");
        }));
        tests.Run("Priority reports keep stage summaries and export only samples from this attempt", () => WithProject(store =>
        {
            using var session = trace.BeginRun(Guid.NewGuid().ToString("N"), "mesh", PerformanceTraceMode.Summary);
            session.RecordPriority("mesh", 4);
            session.RecordPriority("mesh", 33);
            session.Finish(PerformanceStatus.Completed);
            var document = session.Snapshot();
            var summary = document.Summary;
            var directory = store.PathFor($"runs/{summary.RunId}");
            traces.Save(directory, document);
            var measurement = traces.Read(directory, summary.Id).Measurements.Single();
            Check(measurement.Count == 2 && measurement.Total == 37, "Missing priority samples");
            Check(measurement.Minimum == 4 && measurement.Maximum == 33, "Lost priority range");
            using (var events = new BinaryJournal<RunEvent>(Path.Combine(directory, "events.bin"), new RunEventRecordCodec()))
            {
                var payload = new Dictionary<string, object?> { ["stage"] = "mesh", ["highestThreadPriority"] = 4 };
                events.Append(new RunEvent(1, summary.StartedAt.AddSeconds(-10), summary.RunId, "resourceProgress", payload));
                events.Append(new RunEvent(2, summary.StartedAt, summary.RunId, "resourceProgress", payload));
                payload["highestThreadPriority"] = 33;
                events.Append(new RunEvent(3, summary.UpdatedAt, summary.RunId, "resourceProgress", payload));
                events.Append(new RunEvent(4, summary.UpdatedAt.AddSeconds(5), summary.RunId, "resourceProgress", payload));
            }

            var path = Path.Combine(directory, "priority.json");
            exporter.Export(directory, summary.Id, path, "json");
            using var parsed = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(path));
            var samples = parsed.RootElement.GetProperty("prioritySamples");
            Check(samples.GetArrayLength() == 2, "Included other attempts");
            Check(samples[0].GetProperty("highestThreadPriority").GetInt32() == 4, "Lost the initial priority");
            Check(samples[1].GetProperty("highestThreadPriority").GetInt32() == 33, "Lost the ending priority");
            var html = Path.Combine(directory, "priority.html");
            exporter.Export(directory, summary.Id, html, "html");
            Check(File.ReadAllText(html).Contains("priority-chart"), "Priority graph missing");
        }));
        tests.Run("Ending input loading keeps later checkpoints outside its timing and allocation scope", () =>
        {
            using var session = trace.BeginRun("scope-test", "texture");
            using (trace.Begin("texture", PerformanceSpanKind.Stage, stage: "texture"))
            {
                trace.Operation(new OperationProgress("Load inputs", "Loading scene"));
                trace.EndOperation();
                trace.EndOperation();
                using (trace.Begin("texture-layout", PerformanceSpanKind.Checkpoint))
                {
                    trace.Operation(new OperationProgress("UV charts", "Building charts"));
                }
            }

            var document = session.CaptureCheckpoint().Document;
            var stage = document.Spans.Single(span => span.Kind == PerformanceSpanKind.Stage);
            var loading = document.Spans.Single(span => span.Name == "Load inputs");
            var layout = document.Spans.Single(span => span.Name == "texture-layout");
            Check(layout.ParentId == stage.Id, "UV layout must not be nested inside input loading");
            Check(loading.StartMilliseconds + loading.DurationMilliseconds <= layout.StartMilliseconds,
                "Input loading ends before layout starts");
        });
        tests.Run("Summary batch tracing preserves concurrent totals, units and partial flushes", () =>
        {
            using var session = trace.BeginRun("summary", "depth", PerformanceTraceMode.Summary);
            using (trace.Begin("depth", PerformanceSpanKind.Stage, stage: "depth"))
            {
                using var batches = trace.CreateBatchRecorder("stereo", PerformanceBackend.Metal)!;
                Parallel.For(0, 8, worker =>
                {
                    for (var index = 0; index < 513; index++)
                    {
                        batches.Measurement("transfer", 2, "ms");
                        batches.Measurement("transfer", 32, "bytes");
                        batches.Measurement("invalid", double.NaN);
                        var status = index == 0 ? PerformanceStatus.Failed
                            : index == 1 ? PerformanceStatus.Cancelled : PerformanceStatus.Completed;
                        batches.Record(2, 10, 1, status);
                    }
                });
            }

            session.Finish(PerformanceStatus.Completed);
            var saved = session.Snapshot();
            var aggregate = saved.Statistics.Single(value => value.Name == "stereo");
            Check(aggregate.Stage == "depth" && aggregate.Count == 4104 && aggregate.FailedCount == 16,
                "Summary lost the stage, concurrent batches or failures");
            Check(aggregate.Items == 41040 && aggregate.TotalMilliseconds == 8208 && aggregate.GpuMilliseconds == 4104,
                "Summary lost final partial batches or counted them twice");
            Check(aggregate.MaximumMilliseconds == 2 && aggregate.P95UpperMilliseconds == 2,
                "Summary histogram lost samples");
            Check(aggregate.BusyMilliseconds == null && aggregate.MaximumConcurrency == null,
                "Summary must not invent overlap measurements");
            Check(saved.Spans.All(value => value.Name != "stereo") && saved.Summary.DroppedSpans == 0,
                "Summary created individual dispatch scopes");
            var timings = saved.Measurements.Single(value => value.Name == "transfer" && value.Unit == "ms");
            var bytes = saved.Measurements.Single(value => value.Name == "transfer" && value.Unit == "bytes");
            Check(timings.Count == 4104 && timings.Total == 8208 && timings.Minimum == 2 && timings.Maximum == 2,
                "Batched timing measurements changed");
            Check(bytes.Count == 4104 && bytes.Total == 131328 && saved.Measurements.Count == 2,
                "Units collided or non-finite measurements leaked");
            aggregate.Count = -1;
            timings.Count = -1;
            Check(session.Snapshot().Statistics.Single(value => value.Name == "stereo").Count == 4104
                && session.Snapshot().Measurements.All(value => value.Count == 4104), "Snapshots alias summary counters");
        });
        tests.Run("Detailed tracing and untraced execution do not create summary recorders", () =>
        {
            var isolated = new PerformanceTraceService(captureProcessMetrics: false);
            Check(isolated.CreateBatchRecorder("stereo", PerformanceBackend.Metal) == null, "Untraced execution allocated a recorder");
            using var session = isolated.BeginRun("detailed", "depth", PerformanceTraceMode.Detailed);
            Check(isolated.CreateBatchRecorder("stereo", PerformanceBackend.Metal) == null, "Detailed tracing lost dispatch scopes");
        });
        tests.Run("GPU timing survives without unsupported mobile process counters", () =>
        {
            var mobileTrace = new PerformanceTraceService(captureProcessMetrics: false);
            using var session = mobileTrace.BeginRun("mobile", "depth");
            using (mobileTrace.Begin("depth", PerformanceSpanKind.Stage, PerformanceBackend.Mixed, "depth"))
            {
                using var kernel = mobileTrace.Begin("kernel", PerformanceSpanKind.Compute, PerformanceBackend.Metal);
                kernel!.Measure(10, 32, 2.5);
            }

            session.Finish(PerformanceStatus.Completed);
            var saved = session.Snapshot();
            Check(saved.Summary.Status == PerformanceStatus.Completed, "Mobile trace did not complete");
            Check(saved.Statistics.Single(value => value.Name == "kernel").GpuMilliseconds == 2.5, "Mobile GPU timing was lost");
            Check(saved.Summary.CpuMilliseconds == 0, "Disabled process counters were sampled");
        });
        tests.Run("Performance scopes preserve parallel parents and independent snapshots", () =>
        {
            using var session = trace.BeginRun(Guid.NewGuid().ToString("N"), "depth");
            using (trace.Begin("depth", PerformanceSpanKind.Stage, PerformanceBackend.Mixed, "depth"))
            {
                Parallel.For(0, 12, index =>
                {
                    using var image = trace.Begin("image", PerformanceSpanKind.Checkpoint);
                    trace.Operation(new OperationProgress("search", "Searching", index, 12));
                    using var kernel = trace.Begin("kernel", PerformanceSpanKind.Compute, PerformanceBackend.Metal);
                    kernel!.Measure(10, 32, 2.5);
                });
                var first = session.Snapshot();
                first.Spans.Clear();
                first.Statistics[0].Count = -1;
                Check(session.Snapshot().Spans.Count > 0, "Snapshots must own their collections");
            }

            session.Finish(PerformanceStatus.Completed);
            var saved = session.Snapshot();
            var byId = saved.Spans.ToDictionary(span => span.Id);
            foreach (var span in saved.Spans.Where(span => span.Name == "kernel"))
            {
                Check(byId[span.ParentId!.Value].Name == "search", "Parallel operation lost its parent");
                Check(span.Status == PerformanceStatus.Completed && span.DurationMilliseconds >= 0, "Invalid duration/status");
            }

            var aggregate = saved.Statistics.Single(value => value.Name == "kernel");
            Check(aggregate.Count == 12 && aggregate.Items == 120 && aggregate.Bytes == 384, "Aggregate lost parallel work");
            Check(aggregate.GpuMilliseconds == 30 && saved.Summary.Status == PerformanceStatus.Completed, "GPU time or terminal status lost");
        });
        tests.Run("Performance details are bounded without losing stage boundaries or totals", () =>
        {
            using var session = trace.BeginRun(Guid.NewGuid().ToString("N"), "fusion");
            using (trace.Begin("fusion", PerformanceSpanKind.Stage, stage: "fusion"))
            {
                for (var index = 0; index < 20100; index++)
                {
                    using var item = trace.Begin("batch", PerformanceSpanKind.Compute);
                    item!.Measure(1);
                }
            }

            session.Finish(PerformanceStatus.Completed);
            var saved = session.Snapshot();
            Check(saved.Spans.Count == 2001 && saved.Summary.DroppedSpans == 18100, "Timeline is not bounded");
            Check(saved.Spans.Any(span => span.Kind == PerformanceSpanKind.Stage), "Stage boundary was dropped");
            Check(saved.Statistics.Single(value => value.Name == "batch").Items == 20100, "Truncation lost aggregate work");
        });
        tests.Run("Trace journals append new work, recover torn tails, and retain later stages", () => WithProject(store =>
        {
            using var session = trace.BeginRun(Guid.NewGuid().ToString("N"), "matching");
            using (trace.Begin("features", PerformanceSpanKind.Stage, stage: "features"))
            {
                for (var index = 0; index < 2100; index++)
                {
                    using var item = trace.Begin("kernel", PerformanceSpanKind.Compute);
                }
            }

            var first = session.CaptureCheckpoint();
            var directory = store.PathFor($"runs/{first.Document.Summary.RunId}");
            traces.Save(directory, first.Document);
            session.Acknowledge(first);
            var path = Path.Combine(directory, "traces", first.Document.Summary.Id + ".trace.spans.bin");
            var original = File.ReadAllBytes(path);
            PackedTestFiles.WriteTornFrame(path);
            using (trace.Begin("matching", PerformanceSpanKind.Stage, stage: "matching"))
            {
                using var operation = trace.Begin("verify pair", PerformanceSpanKind.Operation);
                using var kernel = trace.Begin("later kernel", PerformanceSpanKind.Compute);
            }

            var next = session.CaptureCheckpoint();
            Check(next.Document.Spans.Count == 3, "An incremental snapshot repeated completed history");
            traces.Save(directory, next.Document);
            session.Acknowledge(next);
            var appended = File.ReadAllBytes(path);
            Check(appended.AsSpan(0, original.Length).SequenceEqual(original), "Previously committed bytes changed");
            var saved = traces.Read(directory, first.Document.Summary.Id);
            Check(saved.Spans.Count == 2004 && saved.Spans.Any(span => span.Name == "later kernel"), "Later-stage detail was lost");
            var length = appended.Length;
            traces.Save(directory, session.CaptureCheckpoint().Document);
            Check(new FileInfo(path).Length == length, "Heartbeat appended old history");
        }));
        tests.Run("Saved traces retain separate attempts, reuse and cancellation", () => WithProject(store =>
        {
            var run = new RunData { Id = Guid.NewGuid().ToString("N"), StorageVersion = 3, Target = "features", Snapshot = store.Load() };
            using (var context = contexts.Create(store, run, default, null))
            {
                context.Start();
                context.Build("features", new Dictionary<string, object?>
                {
                    ["input"] = 1
                }, directory => files.AtomicBytes(Path.Combine(directory, "sample"), [1]));
                context.Complete();
            }

            using (var context = contexts.Create(store, run, default, null))
            {
                context.Start();
                context.Build("features", new Dictionary<string, object?>
                {
                    ["input"] = 1
                }, _ => throw new InvalidOperationException("Cache miss"));
                try
                {
                    context.Build("features", new Dictionary<string, object?>
                    {
                        ["input"] = 2
                    }, _ => throw new OperationCanceledException());
                }
                catch (OperationCanceledException)
                {
                    context.Cancel();
                }
            }

            var directory = store.PathFor($"runs/{run.Id}");
            var attempts = traces.List(directory);
            Check(attempts.Count == 2 && attempts.Select(value => value.Id).Distinct().Count() == 2, "Resume overwrote an attempt");
            var saved = traces.Read(directory, attempts[0].Id);
            Check(saved.Summary.Status == PerformanceStatus.Cancelled, "Cancellation was not saved");
            Check(saved.Spans.Any(span => span.Status == PerformanceStatus.Reused), "Reused time is indistinguishable from computation");
            Check(saved.Spans.Any(span => span.Status == PerformanceStatus.Cancelled), "Failed checkpoint did not close");
            Check(json.Encode(saved).Contains("\"cancelled\"", StringComparison.Ordinal), "Enums must use the typed camel-case wire contract");
            try
            {
                traces.Read(directory, "../run");
                throw new InvalidOperationException("Unsafe attempt path accepted");
            }
            catch (EchoException)
            {
            }
        }));
        tests.Run("Worker recovery closes interrupted traces at the last measured duration", () => WithProject(store =>
        {
            using var session = trace.BeginRun(Guid.NewGuid().ToString("N"), "alignment");
            using var operation = trace.Begin("long solve", PerformanceSpanKind.Operation);
            var snapshot = session.Snapshot();
            var directory = store.PathFor($"runs/{snapshot.Summary.RunId}");
            traces.Save(directory, snapshot);
            traces.RecoverInterrupted(directory, false);
            var recovered = traces.Read(directory, snapshot.Summary.Id);
            Check(recovered.Summary.Status == PerformanceStatus.Interrupted, "Lost worker remained running");
            Check(recovered.Spans.Single().Status == PerformanceStatus.Interrupted, "Unfinished operation remained running");
            Check(recovered.Summary.DurationMilliseconds == snapshot.Summary.DurationMilliseconds, "Recovery invented elapsed time");
        }));
        tests.Run("Metal tracing records real completed batch time without per-dispatch waits", () =>
        {
            using var session = trace.BeginRun(Guid.NewGuid().ToString("N"), "depth");
            using (var gpu = compute.Open(ComputeBackend.Auto, default))
            {
                if (gpu == null)
                {
                    Console.WriteLine("SKIP GPU timing: no Metal device");
                    return;
                }

                gpu.Upload<float>(0, Enumerable.Repeat(1f, 128 * 128).ToArray());
                gpu.Upload<float>(1, new float[128 * 128]);
                gpu.Upload<float>(2, new float[128 * 128]);
                gpu.Allocate(3, 128 * 128 * 4);
                gpu.Dispatch(ComputeKernel.DepthFilter, 128 * 128, [128, 128]);
                gpu.Read<int>(3, new int[128 * 128]);
            }

            session.Finish(PerformanceStatus.Completed);
            var saved = session.Snapshot();
            Check(saved.Spans.Any(span => span.GpuMilliseconds > 0), "Completed GPU duration was not captured");
            Check(saved.Spans.Any(span => span.Name == nameof(ComputeKernel.DepthFilter)), "Kernel was not named");
            Check(Math.Abs(saved.Statistics.Sum(value => value.GpuMilliseconds ?? 0) - saved.Spans.Sum(value => value.GpuMilliseconds ?? 0)) < .0001,
                "GPU duration is duplicated or lost in aggregation");
        });
    }

    private void WithProject(Action<IProjectStore> action)
    {
        var path = Path.Combine(Path.GetTempPath(), "echo-trace-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = stores.Open(path);
            store.Init();
            action(store);
        }
        finally
        {
            Directory.Delete(path, true);
        }
    }

    private void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
