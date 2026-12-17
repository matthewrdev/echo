using Echo.Geometry;
using Echo.Matching;
using Echo.Models;
using Echo.Pipeline;
using Echo.Projects;

namespace Echo.Tests;

public sealed class ProcessingSettingsTests
{
    private readonly IFeatureMatcher matcher;
    private readonly IImagePairSelector selector;

    public ProcessingSettingsTests(IFeatureMatcher matcher, IImagePairSelector selector)
    {
        this.matcher = matcher;
        this.selector = selector;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Automatic view search distance adapts to capture scale and preserves custom settings", () =>
        {
            Check(new Settings().PairSearchDistance == 0, "New projects select Auto");
            new Settings { PairSearchDistance = 0 }.Validate();
            var images = new[] { Capture("a", 0, 10), Capture("b", 20, 10) };
            var priors = new[]
            {
                new CapturePrior(images[0].Gps, images[0].Attitude, new V3(0, 0, 0), null),
                new CapturePrior(images[1].Gps, images[1].Attitude, new V3(20, 0, 0), null)
            };
            var nearby = PairSearchDistanceEstimator.Resolve(0, images, priors);
            priors[1] = new CapturePrior(images[1].Gps, images[1].Attitude, new V3(200, 0, 0), null);
            var distant = PairSearchDistanceEstimator.Resolve(0, images, priors);
            Check(distant > nearby, "Auto expands with capture spread");
            Check(PairSearchDistanceEstimator.Resolve(200, images, priors) == 200, "Custom distance is unchanged");
            images[0].FocalPixels *= 2;
            Check(PairSearchDistanceEstimator.Resolve(0, images, priors) > distant, "Narrower fields of view extend the search");
            Check(PairSearchDistanceEstimator.Resolve(0, [], []) == 500, "Missing metadata uses fallback");
            Check(PairSearchDistanceEstimator.Resolve(0, [images[0]], [priors[0]]) == 500, "Single capture uses fallback");
            priors[1] = new CapturePrior(images[1].Gps, images[1].Attitude, new V3(20000, 0, 0), null);
            Check(PairSearchDistanceEstimator.Resolve(0, images, priors) == 5000, "Auto respects the distance bound");
            foreach (var distance in new[] { 0.0, 200.0, 500.0 })
            {
                using var stream = new MemoryStream();
                var codec = new ProjectSnapshotCodec();
                codec.Write(stream, new ProjectData { Settings = new Settings { PairSearchDistance = distance } });
                var path = Path.GetTempFileName();
                try
                {
                    File.WriteAllBytes(path, stream.ToArray());
                    Check(codec.Read(path).Settings.PairSearchDistance == distance, "Auto and legacy custom distances survive binary snapshots");
                }
                finally
                {
                    File.Delete(path);
                }
            }
        });
        tests.Run("Auto viewing overlap adds distant pairs while short custom ranges exclude them", () =>
        {
            var project = new ProjectData
            {
                Settings = new Settings { PairWindow = 1, GpsPairNeighbours = 0, FrustumPairNeighbours = 4 },
                Images = [Capture("a", 0, 10), Capture("b", 100, 10), Capture("c", 200, 10)]
            };
            var units = project.Images.ToDictionary(photo => photo.Id, photo => photo.Id);
            Check(selector.Select(project, project.Images, units).Any(pair => pair.A == "a" && pair.B == "c"),
                "Auto covers nonsequential overlapping views");
            project.Settings.PairSearchDistance = 1;
            Check(!selector.Select(project, project.Images, units).Any(pair => pair.A == "a" && pair.B == "c"),
                "Custom range controls overlap");
        });
        tests.Run("Smart pairing ignores dates and sequence when views are known", () =>
        {
            var project = new ProjectData
            {
                Settings = new Settings { PairWindow = 1, PairSearchDistance = 50 },
                Images = [Capture("a", 0, 10), Capture("b", 500, 10), Capture("c", 5, 10), Capture("d", 505, 10)]
            };
            project.Images[0].CapturedAt = "2025:01:02 12:00:00";
            project.Images[2].CapturedAt = "2026:12:10 12:00:00";
            var units = project.Images.ToDictionary(photo => photo.Id, photo => photo.Id);
            var pairs = selector.Select(project, project.Images, units);
            Check(pairs.Count == 2, "Adjacent disjoint views must not re-enter through GPS or sequence");
            var bridge = pairs.Single(pair => pair.A == "a" && pair.B == "c");
            Check(bridge.SequenceGap == 2 && bridge.DistanceMetres is > 4 and < 6, "Trace reports actual gap and baseline");
            Check(bridge.OverlapScore > 0 && bridge.Reasons.Contains("frustum"), "Cross-year view overlap");
            project.Images.Reverse();
            var reversed = selector.Select(project, project.Images, units);
            var keys = pairs.Select(pair => pair.A + pair.B).ToHashSet();
            Check(keys.SetEquals(reversed.Select(pair => pair.A + pair.B)), "Spatial selection is independent of import order");
            project.Hints.Add(new Hint { Type = "overlap", ImageId = "a", OtherImageId = "b" });
            var hinted = selector.Select(project, project.Images, units);
            Check(hinted.Single(pair => pair.A == "a" && pair.B == "b").Reasons.SequenceEqual(["overlap"]), "Explicit hint wins");
        });
        tests.Run("Smart rejects divergent and grazing views even when GPS and sequence are close", () =>
        {
            var project = new ProjectData
            {
                Settings = new Settings { PairSearchDistance = 100 },
                Images = [Capture("a", 0, 10), Capture("b", 0, 10)]
            };
            var units = project.Images.ToDictionary(photo => photo.Id, photo => photo.Id);
            foreach (var photo in project.Images)
            {
                photo.FocalPixels = 400;
            }

            project.Images[1].Attitude = new Attitude { Yaw = 90 };
            Check(selector.Select(project, project.Images, units).Count == 0, "Wide lenses cannot override divergent axes");
            project.Images[1] = Capture("b", 176, 10);
            Check(selector.Select(project, project.Images, units).Count == 0, "Uncertainty alone cannot establish overlap");
            project.Hints.Add(new Hint { Type = "tie", ImageId = "a", OtherImageId = "b" });
            Check(selector.Select(project, project.Images, units).Single().Reasons.SequenceEqual(["tie"]), "Manual tie wins");
        });
        tests.Run("Auto rejects far-only overlap without losing nearby or custom-range views", () =>
        {
            var project = new ProjectData
            {
                Images = [Capture("a", 0, 10), Capture("b", 5, 10), Capture("c", 10, 10),
                    Capture("d", 15, 10), Capture("e", 550, 10)]
            };
            var units = project.Images.ToDictionary(photo => photo.Id, photo => photo.Id);
            var pairs = selector.Select(project, project.Images, units);
            Check(pairs.Count == 6 && pairs.All(pair => pair.B != "e"), "A remote station cannot inflate local overlap");
            project.Settings.PairSearchDistance = 1500;
            Check(selector.Select(project, project.Images, units).Any(pair => pair.B == "e"), "Explicit long range is respected");
        });
        tests.Run("Smart falls back only for photos lacking spatial evidence", () =>
        {
            var project = new ProjectData
            {
                Settings = new Settings { PairWindow = 1, PairSearchDistance = 50 },
                Images = [Capture("a", 0, 10), new Photo { Id = "b" }, Capture("c", 5, 10), Capture("d", 500, 10)]
            };
            var units = project.Images.ToDictionary(photo => photo.Id, photo => photo.Id);
            var pairs = selector.Select(project, project.Images, units);
            var fallback = pairs.Where(pair => pair.Reasons.Contains("sequence")).ToList();
            Check(fallback.Count == 2 && fallback.All(pair => pair.A == "b" || pair.B == "b"), "Missing GPS gets both sequence neighbours");
            project.Images[1].Gps = new GeoPosition { Latitude = 0, Longitude = 0 };
            pairs = selector.Select(project, project.Images, units);
            Check(pairs.All(pair => !pair.Reasons.Contains("sequence")), "GPS alone is usable");
            Check(pairs.Any(pair => pair.OverlapScore == null && pair.Reasons.Contains("gps")), "Unknown altitude uses horizontal distance");
        });
        tests.Run("Spatial range pruning retains all overlapping views and respects mixed altitude references", () =>
        {
            var priors = Enumerable.Range(0, 96).Select(index =>
            {
                var centre = new V3((index * 37 % 96) * 11, index % 9, index % 5);
                var position = new GeoPosition { Altitude = 50, UncertaintyMetres = 1 + index % 4 };
                var attitude = new Attitude();
                var view = new CaptureFrustum(centre, CameraGeometry.AttitudeRotation(attitude),
                    .5, .4, 30 + index % 20, position.UncertaintyMetres);
                return new CapturePrior(position, attitude, centre, view);
            }).ToArray();
            var enabled = Enumerable.Repeat(true, priors.Length).ToArray();
            var ranges = new CaptureRangeIndex(priors, enabled, true);
            foreach (var source in priors)
            {
                var candidates = ranges.Candidates(source, out var pruned);
                Check(pruned, "Separated camera clusters should use the range index");
                for (var index = 0; index < priors.Length; index++)
                {
                    var overlap = FrustumOverlap.Score(source.Frustum!, priors[index].Frustum!);
                    Check(overlap == 0 || candidates.Contains(index), "An overlapping camera was pruned");
                }
            }

            priors[0].Position!.AltitudeDatum = "ellipsoid";
            var mixed = new CaptureRangeIndex(priors, enabled, true);
            Check(mixed.Candidates(priors[1], out _).Length == priors.Length, "Mixed references require unrestricted search");
        });
        tests.Run("Spatial ranking favours useful baselines, reliable GPS and distinct camera views", () =>
        {
            var source = new CapturePrior(new GeoPosition { Altitude = 10, UncertaintyMetres = 1 }, new Attitude(), default,
                new CaptureFrustum(default, CameraGeometry.AttitudeRotation(new Attitude()), 0.5, 0.4, 100, 1));
            var centre = new V3(2, 0, 0);
            var lateral = new CapturePrior(source.Position, source.Attitude, centre,
                new CaptureFrustum(centre, CameraGeometry.AttitudeRotation(new Attitude()), 0.5, 0.4, 100, 1));
            var repeated = SpatialPairRanking.Evaluate(source, source, 1, "repeat", true);
            var varied = SpatialPairRanking.Evaluate(source, lateral, 2, "side", true);
            Check(varied.ViewPriority > repeated.ViewPriority, "Lateral separation helps when both views overlap strongly");
            Check(SpatialPairRanking.RepeatsView(source, [source]), "Coincident views are deferred");
            Check(!SpatialPairRanking.RepeatsView(lateral, [source]), "Different baselines remain eligible");
            var uncertain = new CapturePrior(new GeoPosition { UncertaintyMetres = 50 }, null, default, null);
            var unreliable = SpatialPairRanking.Evaluate(source, uncertain, 3, "uncertain", true);
            Check(SpatialPairRanking.CompareDistance(varied, unreliable) < 0, "Reported GPS error affects proximity ranking");
        });
        tests.Run("Mixed altitude references preserve the automatic range across import orders", () =>
        {
            var photos = new[] { Capture("a", 0, 1000), Capture("b", 0, 0), Capture("c", 0, 60) };
            photos[0].Gps!.AltitudeDatum = "ellipsoid";
            var priors = photos.Select(photo => new CapturePrior(photo.Gps, photo.Attitude, default, null)).ToArray();
            var range = PairSearchDistanceEstimator.Resolve(0, photos, priors);
            Check(range == 305, "Only the 60 metre span within the shared datum contributes");
            Array.Reverse(photos);
            Array.Reverse(priors);
            Check(PairSearchDistanceEstimator.Resolve(0, photos, priors) == range, "Range is independent of capture order");
        });
        tests.Run("Matching thresholds control acceptance and preserve rejection counts", () =>
        {
            var a = new FeatureSet { ImageId = "a", Features = [Feature(0), Feature(2)] };
            var first = Feature(0);
            first.Descriptor[0] = .9f;
            first.Descriptor[1] = (float)Math.Sqrt(.19);
            var b = new FeatureSet { ImageId = "b", Features = [first, Feature(3)] };
            var normal = matcher.Match(a, b, new Settings(), default);
            var strictRatio = matcher.Match(a, b, new Settings { MatchRatioThreshold = .05 }, default);
            var strictDistance = matcher.Match(a, b, new Settings { MatchDistanceThreshold = .1 }, default);
            Check(normal.Matches.Count == 1 && normal.Diagnostics!.Accepted == 1, "Default candidate accepted");
            Check(strictRatio.Matches.Count == 0 && strictRatio.Diagnostics!.RejectedAmbiguous == 1, "Ratio filter");
            Check(strictDistance.Matches.Count == 0 && strictDistance.Diagnostics!.RejectedDistance == 1, "Distance filter");
            foreach (var result in new[] { normal, strictRatio, strictDistance })
            {
                var report = result.Diagnostics!;
                Check(report.Accepted + report.RejectedAmbiguous + report.RejectedDistance + report.RejectedNonMutual == a.Features.Count, "Every first-image feature accounted for");
            }
        });
        tests.Run("All-pairs selection and overlap hints expand the requested comparison set", () =>
        {
            var project = new ProjectData
            {
                Images = Enumerable.Range(0, 4).Select(i => new Photo { Id = i.ToString() }).ToList(),
                Settings = new Settings { PairWindow = 1, GpsPairNeighbours = 0 }
            };
            var units = project.Images.ToDictionary(p => p.Id, p => p.Id);
            Check(selector.Select(project, project.Images, units).Count == 3, "Sequential neighbours");
            project.Hints.Add(new Hint { Type = "overlap", ImageId = "0", OtherImageId = "3" });
            Check(selector.Select(project, project.Images, units).Count == 4, "Hint adds a distant pair");
            project.Settings.MatchAllPairs = true;
            Check(selector.Select(project, project.Images, units).Count == 6, "All unique pairs");
        });
        tests.Run("Work settings reject nonfinite values and impossible support counts", () =>
        {
            foreach (var settings in new[]
            {
                new Settings { OptimiseVegetation = true, VegetationTextureScale = double.NaN },
                new Settings { VegetationTextureScale = 0 },
                new Settings { VegetationMeshToleranceMultiplier = 5 },
                new Settings { LineGradientThreshold = double.NaN },
                new Settings { LineGradientThreshold = 0 },
                new Settings { MatchRatioThreshold = double.NaN },
                new Settings { MatchDistanceThreshold = double.PositiveInfinity },
                new Settings { CloudNeighbours = 2, CloudMinimumSupport = 3 },
                new Settings { CloudDepthTolerance = 0 },
                new Settings { CloudWorkerThreads = 257 },
                new Settings { CloudBatchRows = 0 },
                new Settings { CloudReprojectionTolerancePixels = double.NaN },
                new Settings { CloudReprojectionTolerancePixels = 0 },
                new Settings { CloudMinimumParallaxDegrees = double.PositiveInfinity },
                new Settings { CloudMinimumParallaxDegrees = -1 },
                new Settings { FusionDetailMultiplier = 17 },
                new Settings { FusionIslandMode = (IslandTrimMode)999 },
                new Settings { FusionIslandMinimumSizePercent = double.NaN },
                new Settings { FusionIslandMinimumSizePercent = -1 },
                new Settings { FusionIslandMinimumSizePercent = 101 },
                new Settings { TextureSkyMarginPixels = 0 },
                new Settings { TextureSkyMarginPixels = 65 },
                new Settings { MeshIslandMode = (IslandTrimMode)999 },
                new Settings { MeshIslandMinimumAreaPercent = double.NaN },
                new Settings { MeshIslandMinimumAreaPercent = double.PositiveInfinity },
                new Settings { MeshIslandMinimumAreaPercent = -1 },
                new Settings { MeshIslandMinimumAreaPercent = 101 },
                new Settings { TextureJpegQuality = 101 },
                new Settings { TextureSeamBlendPixels = -1 },
                new Settings { TextureSeamBlendPixels = 17 },
                new Settings { TextureColourEnhancement = double.NaN },
                new Settings { TextureColourEnhancement = -.01 },
                new Settings { TextureColourEnhancement = 1.01 },
                new Settings { TextureGutter = 0 },
                new Settings { ProcessingKind = (ProcessingKind)99 },
                new Settings { LodDepth = 0 },
                new Settings { LodDepth = 5 },
                new Settings { LodTextureSize = 512 },
                new Settings { DepthWidth = 8193 },
                new Settings { DepthRefinementSamples = 2 },
                new Settings { DepthNeighbours = 33 },
                new Settings { FrustumPairNeighbours = -1 },
                new Settings { PairSearchDistance = double.NaN },
                new Settings { PairSearchDistance = -1 },
                new Settings { PairSearchDistance = .5 },
                new Settings { PairSearchDistance = 5001 }
            })
            {
                var rejected = false;
                try
                {
                    settings.Validate();
                }
                catch (EchoException)
                {
                    rejected = true;
                }

                Check(rejected, "Invalid setting rejected");
            }
        });
        tests.Run("Frustum overlap includes crossing views and rejects separated volumes", () =>
        {
            double[] forward = [1, 0, 0, 0, 1, 0, 0, 0, 1];
            double[] backward = [-1, 0, 0, 0, 1, 0, 0, 0, -1];
            var lower = new CaptureFrustum(new V3(0, 0, 0), forward, .5, .5, 50, 0);
            var upper = new CaptureFrustum(new V3(0, 10, 0), forward, .5, .5, 50, 0);
            var distant = new CaptureFrustum(new V3(0, 100, 0), forward, .5, .5, 50, 0);
            var away = new CaptureFrustum(new V3(0, 0, -10), backward, .5, .5, 50, 0);
            Check(FrustumOverlap.Score(lower, upper) > 0, "Different heights share viewing volume");
            Check(FrustumOverlap.Score(lower, distant) == 0, "Disjoint elevation ranges");
            Check(FrustumOverlap.Score(lower, away) == 0, "Nearby cameras looking away do not overlap");
            Check(Math.Abs(FrustumOverlap.Score(lower, upper) - FrustumOverlap.Score(upper, lower)) < 1e-12, "Symmetric ranking");
        });
        tests.Run("Spatial selection reaches other flight passes and uses altitude for GPS distance", () =>
        {
            var project = new ProjectData
            {
                Settings = new Settings { PairWindow = 1, GpsPairNeighbours = 0, FrustumPairNeighbours = 2, PairSearchDistance = 100 },
                Images = [Capture("a", 0, 10), Capture("b", 1, 10), Capture("c", 2, 10),
                    Capture("d", 3, 10), Capture("e", 0, 25), Capture("f", 0, 200), Capture("g", 1, 25)]
            };
            var units = project.Images.ToDictionary(photo => photo.Id, photo => photo.Id);
            var pairs = selector.Select(project, project.Images, units);
            Check(pairs.Any(pair => pair.A == "a" && pair.B == "e"), "Non-sequential upper pass included");
            Check(!pairs.Any(pair => pair.A == "a" && pair.B == "f"), "Non-overlapping high capture excluded");
            project.Settings.FrustumPairNeighbours = 0;
            project.Settings.GpsPairNeighbours = 1;
            pairs = selector.Select(project, project.Images, units);
            Check(!pairs.Any(pair => pair.A == "a" && pair.B == "e"), "Altitude separates vertically stacked GPS positions");
            project.Settings.GpsPairNeighbours = 0;
            project.Settings.FrustumPairNeighbours = 2;
            project.Hints.Add(new Hint { Type = "camera", ImageId = "f", Position = project.Images[4].Gps });
            pairs = selector.Select(project, project.Images, units);
            Check(pairs.Any(pair => pair.A == "a" && pair.B == "f"), "Camera position hints guide pair selection");
        });
    }

    private Photo Capture(string imageId, double eastMetres, double altitude)
    {
        return new Photo
        {
            Id = imageId,
            Width = 1000,
            Height = 800,
            FocalPixels = 1000,
            Gps = new GeoPosition { Latitude = 0, Longitude = eastMetres / 111320, Altitude = altitude, UncertaintyMetres = 1 },
            Attitude = new Attitude()
        };
    }

    private Feature Feature(int dimension)
    {
        var feature = new Feature { Descriptor = new float[64] };
        feature.Descriptor[dimension] = 1;
        return feature;
    }

    private void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
