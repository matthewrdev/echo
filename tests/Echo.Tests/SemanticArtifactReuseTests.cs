using Echo.SceneSemantics;
using Echo.Infrastructure;
using Echo.Models;
using Echo.Pipeline.DepthEstimation;
using Echo.Pipeline.Runs;
using Echo.Pipeline.Semantics;
using Echo.Pipeline.Texture;
using Echo.Pipeline;
using Echo.Projects;

namespace Echo.Tests;

public sealed class SemanticArtifactReuseTests
{
    private readonly IProjectStoreFactory stores;
    private readonly IRunContextFactory contexts;
    private readonly IFileOperations files;

    public SemanticArtifactReuseTests(IProjectStoreFactory stores, IRunContextFactory contexts, IFileOperations files)
    {
        this.stores = stores;
        this.contexts = contexts;
        this.files = files;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Classifier preparation transfers ownership once and drains unused sessions", () =>
        {
            var classifier = new TestSceneClassifier();
            using (var preparation = new SemanticSessionPreparation())
            {
                preparation.Start(() => classifier);
                Check(preparation.Take() == classifier, "Transfer prepared session to the classifier");
                Check(preparation.Take() == null, "Only one consumer owns the session");
            }

            Check(classifier.Disposals == 0, "Do not dispose a transferred session");
            classifier.Dispose();
            var unused = new SemanticSessionPreparation();
            unused.Start(() => classifier);
            unused.Dispose();
            unused.Dispose();
            Check(classifier.Disposals == 2, "Dispose an unclaimed session once");
        });

        tests.Run("Prepared classification sessions serve misses and respect project cache hits", () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "echo-prepared-session-" + Guid.NewGuid().ToString("N"));
            var classifier = new TestSceneClassifier { AllowProcessing = false };
            var cache = new SemanticMapCache(Path.Combine(root, "cache"));
            var artifacts = new SceneSemanticArtifacts(classifier, classifier, files, new OrderedWorkExecutor(), cache);
            try
            {
                var store = stores.Open(Path.Combine(root, "project"));
                store.Init();
                store.Edit(project => project.Images.Add(new Photo
                {
                    Id = "a",
                    Name = "a",
                    Source = "a",
                    Hash = "a",
                    SourceHash = new string('a', 64)
                }));
                Check(!cache.MayHaveEntries, "No shared map directory on a fresh cache");
                var ready = new List<SemanticMap>();
                for (var i = 0; i < 2; i++)
                {
                    var run = new RunData { Id = Guid.NewGuid().ToString("N"), Target = "depth", Snapshot = store.Load() };
                    using var context = contexts.Create(store, run, default, null);
                    context.Start();
                    context.SemanticPreparation.Start(() => classifier);
                    artifacts.Build(context, context.Images, onClassified: ready.Add);
                    context.Complete();
                    Check(ready.Count == 1 && ready[0].ImageId == "a", "Only a new inference should trigger an early search");
                    Check(cache.MayHaveEntries, "Existing shared maps suppress eager classification setup");
                    Check(classifier.Classifications == 1 && classifier.ModelRequests == 0, "Only process the first miss");
                    Check(classifier.Disposals == i + 1, "Dispose used and unused sessions after classification");
                }
            }
            finally
            {
                Directory.Delete(root, true);
            }
        });

        tests.Run("Depth classifies only aligned photos and matching can still request every image", () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "echo-partial-depth-" + Guid.NewGuid().ToString("N"));
            var classifier = new TestSceneClassifier();
            var artifacts = new SceneSemanticArtifacts(classifier, classifier, files, new OrderedWorkExecutor(),
                new SemanticMapCache(Path.Combine(root, "cache")));
            try
            {
                var store = stores.Open(Path.Combine(root, "project"));
                store.Init();
                store.Edit(project =>
                {
                    project.Settings.SemanticMode = SemanticMode.Full;
                    project.Settings.RecoverCliffDepth = false;
                    project.Settings.OptimiseVegetation = false;
                    project.Settings.ExcludeVegetationFromMatching = false;
                    foreach (var id in new[] { "a", "b", "c" })
                    {
                        project.Images.Add(new Photo { Id = id, Name = id, Source = id, Hash = id });
                    }
                });

                var scene = new ReconstructionScene
                {
                    Cameras = [new CameraPose { ImageId = "c" }, new CameraPose { ImageId = "a" }]
                };

                var run = new RunData { Id = Guid.NewGuid().ToString("N"), Target = "depth", Snapshot = store.Load() };
                using (var context = contexts.Create(store, run, default, null))
                {
                    context.Start();
                    var photos = DepthSearchPlanning.AlignedPhotos(context.Images, scene);
                    var ready = new List<SemanticMap>();
                    var maps = artifacts.Build(context, photos, onClassified: ready.Add);
                    var units = context.ReadArtifact<Dictionary<string, string>>("semantics", "units.json");
                    Check(ready.Select(map => map.ImageId).SequenceEqual(["a", "c"]), "Search queue must preserve photo order");
                    Check(maps.Keys.SequenceEqual(["a", "c"]) && units.Keys.SequenceEqual(["a", "c"]), "Only persist aligned maps");
                    Check(context.Images.Count == 3 && classifier.Classifications == 2, "Leave the full project unchanged");
                    context.Complete();
                }

                var full = Run(store, artifacts);
                Check(classifier.Classifications == 3, "A full request should classify only the previously unplaced photograph");
                Check(full.Artifacts["semantics"] != run.Artifacts["semantics"], "A subset cannot alias the complete mask inventory");

                var next = new RunData { Id = Guid.NewGuid().ToString("N"), Target = "depth", Snapshot = store.Load() };
                next.Snapshot.Settings.ExcludeVegetationFromMatching = true;
                using var subsequent = contexts.Create(store, next, default, null);
                subsequent.Start();
                var matching = artifacts.Build(subsequent, subsequent.Images, "matching");
                Check(matching.Count == 3, "Matching must retain the unplaced photo before alignment");
                Check(classifier.Classifications == 6, "Matching needs material masks for all three sky-only photos");
                var aligned = DepthSearchPlanning.AlignedPhotos(subsequent.Images, scene);
                var depth = artifacts.Build(subsequent, aligned);
                Check(depth.Count == 2 && !depth.ContainsKey("b"), "Depth should narrow the matching mask inventory");
                Check(classifier.Classifications == 6, "Depth should reuse the matching masks for both aligned photos");
                subsequent.Complete();
            }
            finally
            {
                Directory.Delete(root, true);
            }
        });

        tests.Run("Shared classifications rebind photo identity, preserve all planes and validate content", () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "echo-shared-maps-" + Guid.NewGuid().ToString("N"));
            var cache = new SemanticMapCache(root);
            var hash = new string('a', 64);
            var key = SemanticCacheKeys.Create(hash, "model", "cpu", "algorithm", 2)!;
            var map = new SemanticMap { Width = 2, Height = 1, ImageId = "private-id", Sky = [1, 2], Rock = [3, 4], Vegetation = [5, 6] };
            try
            {
                cache.Store(key, map, default);
                var saved = cache.Read(key, "new", default)!;
                Check(saved.ImageId == "new" && saved.Width == 2 && saved.Height == 1, "Rebind shared result");
                Check(saved.Sky.SequenceEqual(map.Sky) && saved.Rock.SequenceEqual(map.Rock) && saved.Vegetation.SequenceEqual(map.Vegetation), "Preserve every probability");
                Check(SemanticCacheKeys.Create("", "model", "cpu", "algorithm", 2) == null, "Missing source provenance");
                Check(cache.Read(SemanticCacheKeys.Create(hash, "new", "cpu", "algorithm", 2)!, "new", default) == null, "Model change");
                Check(cache.Read(SemanticCacheKeys.Create(hash, "model", "cpu", "next", 2)!, "new", default) == null, "Algorithm change");
                Check(cache.Read(SemanticCacheKeys.Create(hash, "model", "gpu", "algorithm", 2)!, "new", default) == null, "Provider change");
                Check(cache.Read(SemanticCacheKeys.Create(hash, "model", "cpu", "algorithm", 4)!, "new", default) == null, "Resolution change");

                var path = Directory.GetFiles(root, "*.map", SearchOption.AllDirectories).Single();
                var bytes = File.ReadAllBytes(path);
                Check(bytes.AsSpan().IndexOf("private-id"u8) < 0, "Do not cache identifying metadata");
                bytes[9] ^= 1;
                File.WriteAllBytes(path, bytes);
                Check(cache.Read(key, "new", default) == null, "Checksum must reject corruption");
                File.WriteAllBytes(path, bytes[..5]);
                Check(cache.Read(key, "new", default) == null, "Truncation is a cache miss");
                try
                {
                    cache.Store(key, map, new CancellationToken(true));
                    throw new InvalidOperationException("Cancelled cache write succeeded");
                }
                catch (OperationCanceledException)
                {
                    Check(File.ReadAllBytes(path).Length == 5, "Cancelled write left file untouched");
                }

                var written = 0;
                for (var index = 1; written < 9; index++)
                {
                    var candidate = SemanticCacheKeys.Create(index.ToString("x64"), "model", "cpu", "algorithm", 2)!;
                    if (candidate.Digest[..2] == key.Digest[..2])
                    {
                        cache.Store(candidate, map, default);
                        written++;
                    }
                }

                Check(Directory.GetFiles(root, "*.map", SearchOption.AllDirectories).Length == 8, "Bound each cache bucket");
            }
            finally
            {
                Directory.Delete(root, true);
            }
        });

        tests.Run("Cross-project reuse creates an independent checkpoint without opening the model", () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "echo-cross-project-" + Guid.NewGuid().ToString("N"));
            var cachePath = Path.Combine(root, "cache");
            var classifier = new TestSceneClassifier();
            var artifacts = new SceneSemanticArtifacts(classifier, classifier, files, new OrderedWorkExecutor(), new SemanticMapCache(cachePath));
            try
            {
                foreach (var name in new[] { "first", "second" })
                {
                    var store = stores.Open(Path.Combine(root, name));
                    store.Init();
                    store.Edit(project => project.Images.Add(new Photo { Id = name, Name = name, Source = name, Hash = name, SourceHash = new string('b', 64) }));
                    var run = Run(store, artifacts);
                    classifier.AllowProcessing = false;
                    if (name == "second")
                    {
                        var log = PackedTestFiles.ReadEvents(store.PathFor($"runs/{run.Id}/events.bin"));
                        Check(log.Any(record => record.GetRawText().Contains("Reused shared sky")), "Report shared reuse");
                        Directory.Delete(cachePath, true);
                        Run(store, artifacts);
                    }
                }

                Check(classifier.ModelRequests == 1 && classifier.Classifications == 1, "Shared hit and subsequent project hit skip the model");
            }
            finally
            {
                Directory.Delete(root, true);
            }
        });

        tests.Run("Sky-only full tiles cannot satisfy a later material request in either cache", () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "echo-sky-only-" + Guid.NewGuid().ToString("N"));
            var classifier = new TestSceneClassifier();
            var artifacts = new SceneSemanticArtifacts(classifier, classifier, files, new OrderedWorkExecutor(),
                new SemanticMapCache(Path.Combine(root, "cache")));
            try
            {
                var store = stores.Open(Path.Combine(root, "project"));
                store.Init();
                store.Edit(project =>
                {
                    project.Images.Add(new Photo { Id = "a", Source = "a", Name = "a", Hash = "a", SourceHash = new string('c', 64) });
                    project.Settings.SemanticMode = SemanticMode.Full;
                    project.Settings.OptimiseVegetation = false;
                    project.Settings.RecoverCliffDepth = false;
                    project.Settings.ExcludeVegetationFromMatching = false;
                });
                var sky = Run(store, artifacts);
                Check(new SemanticInferencePlan(sky.Snapshot.Settings).FullSkyOnly, "Skip unused rock context");
                store.Edit(project => project.Settings.RecoverCliffDepth = true);
                var material = Run(store, artifacts);
                Check(!new SemanticInferencePlan(material.Snapshot.Settings).FullSkyOnly, "Cliff recovery needs rock context");
                Check(material.Artifacts["semantics"] != sky.Artifacts["semantics"], "Isolate project checkpoints");
                Check(classifier.Classifications == 2, "Do not accept a shared sky-only result for cliff recovery");
                classifier.AllowProcessing = false;
                store.Edit(project => project.Settings.RecoverCliffDepth = false);
                Check(Run(store, artifacts).Artifacts["semantics"] == sky.Artifacts["semantics"], "Prefer the original sky checkpoint");
            }
            finally
            {
                Directory.Delete(root, true);
            }
        });

        tests.Run("Optimised sky honours horizon changes and never supplies vegetation masks", () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "echo-sky-pose-" + Guid.NewGuid().ToString("N"));
            var store = stores.Open(root);
            store.Init();
            try
            {
                var classifier = new TestSceneClassifier();
                var artifacts = new SceneSemanticArtifacts(classifier, classifier, files, new OrderedWorkExecutor(),
                    new SemanticMapCache(Path.Combine(root, "cache")));
                store.Edit(project => project.Images.Add(new Photo
                {
                    Id = "a",
                    Source = "a",
                    Hash = "a",
                    Name = "a",
                    SourceHash = new string('a', 64)
                }));

                var camera = new CameraPose { ImageId = "a", FocalPixels = 900 };
                var scene = new ReconstructionScene { Cameras = [camera], Origin = new GeoPosition() };
                void Classify(string alignment)
                {
                    var run = new RunData { Id = Guid.NewGuid().ToString("N"), Target = "depth", Snapshot = store.Load() };
                    using var context = contexts.Create(store, run, default, null);
                    context.Start();
                    run.Artifacts["alignment"] = "artifacts/alignment/" + alignment;
                    artifacts.Build(context, context.Images, scene: scene);
                    context.Complete();
                }

                Classify("first");
                Check(classifier.LastModel == SemanticModelKind.Sky, "Load the small sky model");
                Classify("second");
                Check(classifier.Classifications == 1, "Unchanged camera rays reuse predictions");
                camera.FocalPixels = 1200;
                Classify("third");
                Check(classifier.Classifications == 2, "A different horizon requires a new prediction");
                scene.Origin = null;
                Classify("local");
                Check(classifier.Classifications == 3, "Do not use georeferenced sky recovery in local coordinates");
                store.Edit(project => project.Settings.OptimiseVegetation = true);
                Classify("local");
                Check(classifier.LastModel == SemanticModelKind.Scene, "Request the scene model for vegetation");
                Check(classifier.Classifications == 4, "Neither cache may alias sky and vegetation");
            }
            finally
            {
                Directory.Delete(root, true);
            }
        });

        tests.Run("Hybrid reuses raw photo predictions but isolates geometry across alignments", () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "echo-hybrid-" + Guid.NewGuid().ToString("N"));
            var store = stores.Open(root);
            store.Init();
            try
            {
                var classifier = new TestSceneClassifier();
                var cache = new SemanticMapCache(Path.Combine(root, "cache"));
                var artifacts = new SceneSemanticArtifacts(classifier, classifier, files, new OrderedWorkExecutor(), cache);
                var photo = new Photo { Id = "a", Hash = "a", SourceHash = new string('a', 64), Width = 20, Height = 10 };
                store.Edit(project =>
                {
                    project.Images.Add(photo);
                    project.Settings.SemanticMode = SemanticMode.Hybrid;
                });
                var plan = new SemanticInferencePlan(store.Load().Settings);
                var key = SemanticCacheKeys.Create(photo.SourceHash, classifier.Fingerprint, classifier.Implementation,
                    plan.CacheVersion, plan.ResolutionDivisor);
                cache.Store(key!, new SemanticMap
                {
                    ImageId = photo.Id,
                    Width = 2,
                    Height = 1,
                    Sky = [0, 220],
                    Vegetation = [0, 0],
                    Rock = [0, 0]
                }, default);
                var scene = new ReconstructionScene
                {
                    Cameras = [new CameraPose { ImageId = "a" }, new CameraPose { ImageId = "b", Centre = [1, 0, 0] }]
                };
                foreach (var x in new[] { 5, 15 })
                {
                    scene.Points.Add(new CloudPoint
                    {
                        ImageA = "a",
                        ImageB = "b",
                        PixelA = [x, 5],
                        PixelB = [x - 1, 5],
                        Position = [0, 0, 5]
                    });
                }

                for (var i = 0; i < 3; i++)
                {
                    var run = new RunData { Id = Guid.NewGuid().ToString("N"), Target = "depth", Snapshot = store.Load() };
                    using var context = contexts.Create(store, run, default, null);
                    context.Start();
                    run.Artifacts["alignment"] = i == 0 ? "artifacts/alignment/first" : "artifacts/alignment/second";
                    var maps = artifacts.Build(context, context.Images, scene: scene);
                    var expected = i == 0 ? 203 : 220;
                    Check(maps["a"].SkySamples[1] == expected, "Use the current alignment for depth");
                    var texture = new TextureSemanticSource().Read(context);
                    Check(texture["a"].SkySamples[1] == expected, "Texture must use the same stored mask");
                    context.Complete();
                    scene.Points.Clear();
                }

                Check(classifier.Classifications == 0, "Do not rerun inference when only alignment changes");
            }
            finally
            {
                Directory.Delete(root, true);
            }
        });

        tests.Run("Semantic modes isolate checkpoints, preserve full results and skip disabled classification", () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "echo-modes-" + Guid.NewGuid().ToString("N"));
            var store = stores.Open(root);
            store.Init();
            try
            {
                var classifier = new TestSceneClassifier();
                var artifacts = new SceneSemanticArtifacts(classifier, classifier, files, new OrderedWorkExecutor(), new SemanticMapCache(Path.Combine(root, "cache")));
                store.Edit(project =>
                {
                    project.Images.Add(new Photo { Id = "photo", Name = "test", Source = "test", Hash = "test", SourceHash = new string('a', 64) });
                    project.Settings.SemanticMode = SemanticMode.Off;
                    project.Settings.OptimiseVegetation = true;
                    project.Settings.RecoverCliffDepth = true;
                    project.Settings.ExcludeVegetationFromMatching = true;
                });
                var off = Run(store, artifacts);
                Check(!off.Artifacts.ContainsKey("semantics") && classifier.ModelRequests == 0, "Off skips loading the model");
                var settings = off.Snapshot.Settings;
                settings.ApplySemanticMode();
                Check(!settings.DepthSuppressSky && !settings.TextureSuppressSky, "Off disables both sky consumers");
                Check(!settings.RecoverCliffDepth && !settings.OptimiseVegetation && !settings.ExcludeVegetationFromMatching, "Off disables material consumers");
                Check(store.Load().Settings.OptimiseVegetation, "Keep project preferences");
                store.Edit(project => project.Settings.SemanticMode = SemanticMode.Full);
                var full = Run(store, artifacts).Artifacts["semantics"];
                store.Edit(project => project.Settings.SemanticMode = SemanticMode.SinglePass);
                var single = Run(store, artifacts).Artifacts["semantics"];
                store.Edit(project => project.Settings.SemanticMode = SemanticMode.Lightweight);
                var adaptive = Run(store, artifacts).Artifacts["semantics"];
                Check(single != full && adaptive != single && adaptive != full, "Separate mode identities");
                store.Edit(project =>
                {
                    project.Settings.OptimiseVegetation = false;
                    project.Settings.RecoverCliffDepth = false;
                    project.Settings.ExcludeVegetationFromMatching = false;
                });
                Check(Run(store, artifacts).Artifacts["semantics"] != adaptive, "Material refinement changes adaptive identity");
                store.Edit(project => project.Settings.SemanticMode = SemanticMode.Full);
                Check(Run(store, artifacts).Artifacts["semantics"] == full && classifier.Classifications == 4, "Full checkpoint reused");
            }
            finally
            {
                Directory.Delete(root, true);
            }
        });

        tests.Run("Photo classifications reuse saved work without loading a model and report reuse accurately", () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "echo-semantic-reuse-" + Guid.NewGuid().ToString("N"));
            var store = stores.Open(root);
            store.Init();
            try
            {
                store.Edit(project =>
                {
                    project.Settings.DepthSuppressSky = true;
                    project.Images.Add(new Photo { Id = "one", Name = "one.jpg", Hash = "one", SourceHash = "original", Source = "one.jpg" });
                    project.Images.Add(new Photo { Id = "two", Name = "two.jpg", Hash = "two", SourceHash = "original", Source = "two.jpg" });
                });
                var classifier = new TestSceneClassifier();
                var artifacts = new SceneSemanticArtifacts(classifier, classifier, files, new OrderedWorkExecutor(), new SemanticMapCache(Path.Combine(root, "cache")));
                Run(store, artifacts);
                Check(classifier.Classifications == 2 && classifier.ModelRequests == 1, "One session classifies both photos");
                classifier.AllowProcessing = false;
                var reused = Run(store, artifacts);
                Check(classifier.Classifications == 2 && classifier.ModelRequests == 1, "Second run skips model processing entirely");
                var log = string.Join("\n", PackedTestFiles.ReadEvents(store.PathFor($"runs/{reused.Id}/events.bin")).Select(record => record.GetRawText()));
                Check(log.Contains("Reused saved sky") && !log.Contains("Detecting sky"), "Reuse must not masquerade as fresh inference");
                var textureRun = new RunData
                {
                    Id = Guid.NewGuid().ToString("N"),
                    Target = "texture",
                    Snapshot = store.Load(),
                    Artifacts = new Dictionary<string, string>(reused.Artifacts)
                };
                textureRun.Snapshot.Settings.TextureSuppressSky = false;
                textureRun.Snapshot.Settings.OptimiseVegetation = true;
                using (var textureContext = contexts.Create(store, textureRun, default, null))
                {
                    var source = new TextureSemanticSource();
                    Check(source.Read(textureContext).Count == 2, "Vegetation texture allocation needs semantics even with sky suppression disabled");
                    textureRun.Snapshot.Settings.OptimiseVegetation = false;
                    Check(source.Read(textureContext).Count == 0, "Unused semantics need not be loaded");
                }

                classifier.AllowProcessing = true;
                store.Edit(project => project.Images[0].SourceHash = "changed");
                Run(store, artifacts);
                Check(classifier.Classifications == 3, "Only changed photos need fresh inference");
                classifier.Implementation = "test-coreml-1";
                Run(store, artifacts);
                Check(classifier.Classifications == 5, "Changing the inference implementation must invalidate cached probabilities");
                classifier.Implementation = "test-cpu-1";
                classifier.AllowProcessing = false;
                Run(store, artifacts);
                Check(classifier.Classifications == 5, "Switching back to CPU reuses its compatible probability maps");
            }
            finally
            {
                Directory.Delete(root, true);
            }
        });
    }

    private RunData Run(IProjectStore store, SceneSemanticArtifacts artifacts)
    {
        var run = new RunData { Id = Guid.NewGuid().ToString("N"), Target = "depth", Snapshot = store.Load() };
        using var context = contexts.Create(store, run, default, null);
        context.Start();
        artifacts.Build(context, context.Images);
        context.Complete();
        return run;
    }
}
