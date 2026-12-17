using System.Text.Json;
using Echo.Models;
using Echo.Geometry;
using Echo.Reconstruction;
using Echo.Projects;
using Echo.Optimization;

namespace Echo.Tests;

public sealed class VisualReconstructionTests
{
    private readonly IReconstructor reconstructor;

    private readonly ISurveyControl surveyControl;
    private readonly IBundleAdjuster bundleAdjuster;

    public VisualReconstructionTests(IReconstructor reconstructor, ISurveyControl surveyControl, IBundleAdjuster bundleAdjuster)
    {
        this.reconstructor = reconstructor;
        this.surveyControl = surveyControl;
        this.bundleAdjuster = bundleAdjuster;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Visual seeds favour the largest strongly connected photo group over an isolated high-score pair", SeedCoverage);
        tests.Run("Planar camera registration survives noisy observations and false matches", PlanarRegistration);
        tests.Run("Local bundle refinement corrects the seed baseline without changing scale", LocalBundleGauge);
        tests.Run("Two-view frontier landmarks register the next camera without changing published points", FrontierRegistration);
        tests.Run("Survey camera accuracy survives packed run snapshots", SurveyCameraAccuracySnapshot);
        tests.Run("Survey control adjusts the scene and leaves check points independent", SurveyControlReference);
        tests.Run("Robust similarity recovers scale and orientation despite GPS outliers", SimilarityReference);
        tests.Run("Collinear camera positions do not invent a geographic orientation", CollinearReference);
        tests.Run("Visual initialization preserves one scene despite inconsistent camera priors", () => VisualInitialization(0, false));
        tests.Run("A well-supported visual reconstruction does not restart for an isolated photo", () => VisualInitialization(1, true));
        tests.Run("Weak visual coverage stops seed recovery after repeated no-gain attempts", () => VisualInitialization(1, false));
        tests.Run("Nadir flights verify initialization against image tracks", NadirInitialization);
        tests.Run("Verified photo overlaps repair a locally consistent but misregistered camera group", OverlapRecovery);
    }

    private void SeedCoverage()
    {
        var priors = new[] { "a", "b", "c", "d", "e", "f" }.ToDictionary(id => id, _ => default(CameraPrior));
        var isolated = new ImagePair { A = "a", B = "b", Matches = Enumerable.Repeat(new Match(), 3000).ToList() };
        var bridge = new ImagePair { A = "b", B = "c", Matches = Enumerable.Repeat(new Match(), 14).ToList() };
        var first = new ImagePair { A = "c", B = "d", Matches = Enumerable.Repeat(new Match(), 120).ToList() };
        var best = new ImagePair { A = "d", B = "e", Matches = Enumerable.Repeat(new Match(), 200).ToList() };
        var last = new ImagePair { A = "f", B = "e", Matches = Enumerable.Repeat(new Match(), 100).ToList() };
        var ranked = VisualSeedRanking.Rank([isolated, bridge, first, best, last], priors);
        Check(ranked.SequenceEqual([best, first, last, isolated]), "Rank by connected cameras, then pair quality");
        Check(!VisualSeedRanking.Rank([bridge], priors).Any(), "A weak bridge cannot seed registration");
    }

    private void LocalBundleGauge()
    {
        for (var axis = 0; axis < 3; axis++)
        {
            var project = new ProjectData { Settings = new Settings { BundleIterations = 100 } };
            var scene = new ReconstructionScene();
            double[] baseline = [0, 0, 0];
            baseline[axis] = 1.2;
            double[][] centres = [[0, 0, 0], baseline, [1.6, .8, .3], [2, .3, .7], [.6, 1.1, .8]];
            var truth = new List<CameraPose>();
            for (var index = 0; index < centres.Length; index++)
            {
                var photo = new Photo { Id = index.ToString(), Camera = "synthetic", Width = 1000, Height = 800, FocalPixels = 850 };
                project.Images.Add(photo);
                truth.Add(new CameraPose { ImageId = photo.Id, Centre = centres[index], FocalPixels = 850 });
                var estimate = centres[index].ToArray();
                if (index == 1)
                {
                    estimate[(axis + 1) % 3] += .15;
                    estimate[(axis + 2) % 3] -= .1;
                }

                scene.Cameras.Add(new CameraPose { ImageId = photo.Id, Centre = estimate, FocalPixels = 850 });
            }

            var random = new Random(194);
            var points = Enumerable.Range(0, 150)
                .Select(_ => new V3(random.NextDouble() * 5 - 2.5, random.NextDouble() * 4 - 2, 8 + random.NextDouble() * 6)).ToArray();
            var pairs = new List<ImagePair>();
            for (var first = 0; first < truth.Count; first++)
            {
                for (var second = first + 1; second < truth.Count; second++)
                {
                    var pair = new ImagePair { A = truth[first].ImageId, B = truth[second].ImageId };
                    foreach (var point in points)
                    {
                        pair.Matches.Add(new Match
                        {
                            A = CameraGeometry.Project(project.Images[first], truth[first], point)![..2],
                            B = CameraGeometry.Project(project.Images[second], truth[second], point)![..2]
                        });
                    }

                    pairs.Add(pair);
                }
            }

            bundleAdjuster.Refine(project, scene, pairs, CancellationToken.None);
            Check((new V3(scene.Cameras[1].Centre) - new V3(baseline)).Length < .001,
                "The seed camera must correct both baseline-direction coordinates.");
            Check(scene.Cameras[1].Centre[axis] == baseline[axis] && scene.Cameras[0].Centre.All(value => value == 0),
                "Refinement must retain the scale coordinate and first camera position.");
            Check(scene.Bundle!.FinalMedianError < .01, "The recovered camera geometry must explain the observations.");
        }
    }

    private void FrontierRegistration()
    {
        var photos = Enumerable.Range(0, 4).Select(index => new Photo
        {
            Id = index.ToString(),
            Width = 1000,
            Height = 800,
            FocalPixels = 850
        }).ToDictionary(photo => photo.Id);
        var cameras = Enumerable.Range(0, 4).Select(index => new CameraPose
        {
            ImageId = index.ToString(),
            Centre = [index - 1.0, 0, 0]
        }).ToArray();
        var scene = new ReconstructionScene { Cameras = cameras.Take(3).ToList() };
        var frontier = new ImagePair { A = "1", B = "2" };
        var next = new ImagePair { A = "2", B = "3" };
        var random = new Random(472);
        for (var index = 0; index < 100; index++)
        {
            var point = new V3(random.NextDouble() * 6 - 3, random.NextDouble() * 4 - 2, 12 + random.NextDouble() * 6);
            var first = CameraGeometry.Project(photos["1"], cameras[1], point)![..2];
            var second = CameraGeometry.Project(photos["2"], cameras[2], point)![..2];
            var third = CameraGeometry.Project(photos["3"], cameras[3], point)![..2];
            frontier.Matches.Add(new Match { A = first, B = second });
            next.Matches.Add(new Match { A = second, B = third });
        }

        // The bundle has no three-camera tracks for this newly visible area yet.
        List<ImagePair> pairs = [frontier, next];
        Check(CameraRegistrar.Register(photos["3"], pairs, scene.Points, new Random(93)) == null,
            "The fixture must require provisional two-view landmarks.");
        var provisional = VisualRegistrationLandmarks.Build(scene, photos, pairs, CancellationToken.None);
        var pose = CameraRegistrar.Register(photos["3"], pairs, provisional, new Random(93));
        Check(pose != null && (new V3(pose.Centre) - new V3(cameras[3].Centre)).Length < .01,
            "The next camera must recover its known pose from frontier landmarks.");
        Check(scene.Points.Count == 0, "Provisional two-view points must not leak into the published result.");
        scene.Points.Add(provisional[0]);
        var preserved = VisualRegistrationLandmarks.Build(scene, photos, pairs, CancellationToken.None);
        Check(ReferenceEquals(preserved[0], scene.Points[0]) && preserved.Count == provisional.Count,
            "Established landmarks must be retained without duplicate observations.");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        try
        {
            VisualRegistrationLandmarks.Build(scene, photos, pairs, cancellation.Token);
            throw new InvalidOperationException("Cancelled landmark recovery continued.");
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void PlanarRegistration()
    {
        var photo = new Photo { Id = "target", Width = 1000, Height = 700, FocalPixels = 850 };
        var truth = new CameraPose
        {
            ImageId = photo.Id,
            Centre = [4, 2, 1],
            Rotation = CameraGeometry.AttitudeRotation(new Attitude { Yaw = 8, Pitch = -4 })
        };
        var random = new Random(713);
        var points = new List<CloudPoint>();
        var pair = new ImagePair { A = "known", B = photo.Id };
        for (var i = 0; i < 160; i++)
        {
            var point = new V3(random.NextDouble() * 20 - 10, random.NextDouble() * 10 - 5, -25);
            var pixel = CameraGeometry.Project(photo, truth, point)![..2];
            pixel[0] += (random.NextDouble() - .5) * .2;
            pixel[1] += (random.NextDouble() - .5) * .2;
            if (i % 3 == 0)
            {
                pixel = [random.NextDouble() * 1000, random.NextDouble() * 700];
            }

            double[] key = [i, i * 2];
            points.Add(new CloudPoint
            {
                ImageA = "known",
                PixelA = key,
                ImageB = "known2",
                PixelB = key,
                Position = point.Array
            });
            pair.Matches.Add(new Match { A = key, B = pixel });
        }

        var pose = CameraRegistrar.Register(photo, [pair], points, new Random(93));
        Check(pose != null, "Planar camera was not registered");
        Check((new V3(pose!.Centre) - new V3(truth.Centre)).Length < .05, "Planar pose position exceeds 5 cm error");
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        try
        {
            CameraRegistrar.Register(photo, [pair], points, new Random(93), cancelled.Token);
            throw new InvalidOperationException("Cancelled registration continued");
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void SurveyCameraAccuracySnapshot()
    {
        var snapshot = new ProjectData();
        snapshot.Hints.Add(new Hint
        {
            Id = "survey-camera",
            ImageId = "camera",
            Position = new GeoPosition
            {
                Latitude = -33,
                Longitude = 150,
                Altitude = 41,
                AltitudeDatum = "WGS84 ellipsoid",
                UncertaintyMetres = .03
            },
            VerticalUncertaintyMetres = .07
        });
        var codec = new ProjectSnapshotCodec();
        var path = Path.GetTempFileName();
        try
        {
            using (var stream = File.Create(path))
            {
                codec.Write(stream, snapshot);
            }

            var restored = codec.Read(path).Hints.Single();
            Check(restored.VerticalUncertaintyMetres == .07, "Vertical uncertainty disappeared from the saved snapshot");
            Check(restored.Position?.UncertaintyMetres == .03, "Horizontal uncertainty changed in the saved snapshot");
        }
        finally
        {
            File.Delete(path);
        }
    }

    private void SurveyControlReference()
    {
        var origin = new GeoPosition
        {
            Latitude = -33,
            Longitude = 150,
            Altitude = 100,
            AltitudeDatum = "WGS84 ellipsoid"
        };
        var first = new Photo { Id = "first", Width = 1000, Height = 800, FocalPixels = 800 };
        var second = new Photo { Id = "second", Width = 1000, Height = 800, FocalPixels = 800 };
        var firstCamera = new CameraPose { ImageId = first.Id, Centre = [-1, 0, -10] };
        var secondCamera = new CameraPose { ImageId = second.Id, Centre = [1, 0, -10] };
        var project = new ProjectData { Images = [first, second] };
        var scene = new ReconstructionScene { Cameras = [firstCamera, secondCamera] };
        V3[] landmarks = [new(0, 0, 0), new(2, 0, 0), new(0, 2, 0), new(1, 1, 1)];
        for (var index = 0; index < landmarks.Length; index++)
        {
            var point = landmarks[index];
            var check = index == landmarks.Length - 1;
            var target = GeographicCoordinates.FromLocal(point * 2 + (check ? new V3(.3, .4, 0) : new V3()), origin);
            target.UncertaintyMetres = .01;
            project.Hints.Add(new Hint
            {
                Id = $"survey-{index}",
                Type = check ? "survey-check" : "ground-control",
                ImageId = first.Id,
                OtherImageId = second.Id,
                Pixel = CameraGeometry.Project(first, firstCamera, point)![..2],
                OtherPixel = CameraGeometry.Project(second, secondCamera, point)![..2],
                Position = target
            });
        }

        var result = surveyControl.Apply(project, scene, default);
        Check(result.Points.Count(point => point.WithinControlTolerance) == 3, "Survey controls did not constrain the fit");
        Check(Math.Abs(result.CheckHorizontalRmseMetres!.Value - .3) < 1e-5, "Independent horizontal check error was absorbed by the fit");
        Check(Math.Abs(result.CheckVerticalRmseMetres!.Value - .4) < 1e-5, "Independent vertical check error was absorbed by the fit");
        Check(Math.Abs(scene.Cameras[1].Centre[0] - 2) < 1e-5, "Survey scale did not reach the cameras");
    }

    private void SimilarityReference()
    {
        var truth = new SimilarityTransform(7.3,
            CameraGeometry.AttitudeRotation(new Attitude { Yaw = 28, Pitch = -12, Roll = 4 }), new V3(18, -6, 30));
        var random = new Random(31);
        var positions = new List<PositionCorrespondence>();
        for (var i = 0; i < 50; i++)
        {
            var source = new V3(random.NextDouble() * 10, random.NextDouble() * 4, random.NextDouble() * 8);
            var target = truth.Apply(source);
            if (i % 4 == 0)
            {
                target += new V3(100, -200, 300);
            }

            positions.Add(new PositionCorrespondence(source, target, .1));
        }

        var result = SimilarityEstimator.Estimate(positions, new Random(817), default);
        Check(result != null, "Consistent geographic reference was rejected");
        foreach (var position in positions)
        {
            Check((result!.Apply(position.Source) - truth.Apply(position.Source)).Length < 1e-8,
                "GPS outliers distorted the visual reference");
        }
    }

    private void CollinearReference()
    {
        var positions = Enumerable.Range(0, 10).Select(index =>
            new PositionCorrespondence(new V3(index, 0, 0), new V3(0, index * 3, 1), 1)).ToArray();
        Check(SimilarityEstimator.Estimate(positions, new Random(817), default) == null,
            "Collinear positions cannot constrain rotation around the flight line");
    }

    private void VisualInitialization(int disconnected, bool larger)
    {
        var project = new ProjectData
        {
            Settings = new Settings { BundleIterations = 50, ComputeBackend = ComputeBackend.Cpu }
        };
        V3[] centres = [new(-4, 0, 0), new(-2, 1, .2), new(0, -.5, 0), new(2, .5, -.2), new(4, 2, 1)];
        if (larger)
        {
            centres = [.. centres, new(-3, 2, .5), new(-1, -1.5, -.3), new(1, 2, .4), new(3, -1, 0)];
        }

        var truth = new List<CameraPose>();
        for (var i = 0; i < centres.Length; i++)
        {
            var offset = i % 2 == 0 ? 2 : -2;
            var photo = new Photo
            {
                Id = "camera-" + i,
                Width = 1000,
                Height = 700,
                FocalPixels = 850,
                Gps = new GeoPosition
                {
                    Latitude = -33 - centres[i].Z / 111000,
                    Longitude = 150 + (centres[i].X + offset) / 93000,
                    Altitude = 100 + centres[i].Y + offset,
                    UncertaintyMetres = 10
                },
                Attitude = new Attitude { Yaw = i % 2 == 0 ? 166 : 194, Pitch = offset * 3 }
            };
            project.Images.Add(photo);
            truth.Add(new CameraPose { ImageId = photo.Id, Centre = centres[i].Array });
        }

        var random = new Random(132);
        var points = Enumerable.Range(0, 240).Select(_ =>
            new V3(random.NextDouble() * 12 - 6, random.NextDouble() * 8 - 4, 18 + random.NextDouble() * 10)).ToArray();
        var pixels = project.Images.Select((photo, index) => points.Select(point =>
            CameraGeometry.Project(photo, truth[index], point)![..2]).ToArray()).ToArray();
        var pairs = new List<ImagePair>();
        for (var a = 0; a < project.Images.Count; a++)
        {
            for (var b = a + 1; b < project.Images.Count; b++)
            {
                var pair = new ImagePair { A = project.Images[a].Id, B = project.Images[b].Id };
                for (var point = 0; point < points.Length; point++)
                {
                    pair.Matches.Add(new Match { A = pixels[a][point], B = pixels[b][point] });
                }

                pairs.Add(pair);
            }
        }

        for (var index = 0; index < disconnected; index++)
        {
            project.Images.Add(new Photo { Id = "isolated-" + index, Width = 1000, Height = 700, FocalPixels = 850 });
        }

        var snapshot = JsonSerializer.Serialize(project);
        var updates = new List<OperationProgress>();
        var scene = reconstructor.Align(project, pairs, default, progress: updates.Add);
        Check(updates.All(update => update.Steps != null && update.StepIndex >= 0 && update.StepIndex < update.Steps.Length),
            "Every alignment operation identifies its active substep");
        Check(updates.Any(update => update.Operation == "Register visual cameras" && update.Message.Contains("Registration pass")),
            "Visual registration reports its repeated passes");
        Check(updates.Any(update => update.Operation == "Triangulation" && update.Completed == update.Total && update.Total > 0),
            "Triangulation publishes completed pair counts");
        Check(updates.Any(update => update.Operation == "Solve bundle camera system" && update.Message.Contains("Bundle iteration")),
            "Bundle solving identifies the iteration rather than pretending to be one indefinite operation");
        Check(updates.Last().Operation == "Reference visual reconstruction", "Final visual referencing is visible");
        Check(scene.Cameras.Count == centres.Length && scene.Unplaced.Count == disconnected, "Visual registration lost photographs or hid isolated inputs");
        var attempts = updates.Count(update => update.Message.StartsWith("Testing visual seed", StringComparison.Ordinal));
        Check(attempts == (disconnected > 0 && !larger ? 3 : 1), "Seed recovery repeated a supported alignment or exceeded its bounded no-gain search.");
        Check(scene.Cameras.All(camera => camera.Source.Contains("visual", StringComparison.Ordinal)), "GPS poses bypassed visual registration");
        Check(scene.Origin != null, "Visual reconstruction was not georeferenced");
        Check(scene.Bundle!.FinalMedianError < .05, "Visual observations no longer agree");
        var correspondences = scene.Cameras.Select(camera => new PositionCorrespondence(new V3(camera.Centre),
            centres[project.Images.FindIndex(photo => photo.Id == camera.ImageId)], 10)).ToArray();
        var reference = SimilarityEstimator.Estimate(correspondences, new Random(817), default);
        Check(reference != null, "Could not compare camera geometry to truth");
        Check(correspondences.All(position => (reference!.Apply(position.Source) - position.Target).Length < .05),
            "Noisy camera metadata split the reconstructed camera geometry");
        var cameras = scene.Cameras.ToDictionary(camera => camera.ImageId);
        var photos = project.Images.ToDictionary(photo => photo.Id);
        foreach (var point in scene.Points)
        {
            var pixel = CameraGeometry.Project(photos[point.ImageA], cameras[point.ImageA], new V3(point.Position));
            Check(pixel != null, "Geographic referencing put a retained point behind its camera");
            var error = Math.Sqrt(Math.Pow(pixel![0] - point.PixelA[0], 2) + Math.Pow(pixel[1] - point.PixelA[1], 2));
            Check(error < .1, "Geographic referencing changed the visual projection");
        }

        Check(JsonSerializer.Serialize(project) == snapshot, "Alignment changed imported metadata or the run snapshot");
    }

    private void NadirInitialization()
    {
        var origin = new GeoPosition
        {
            Latitude = -33,
            Longitude = 150,
            Altitude = 100,
            AltitudeDatum = "WGS84 ellipsoid"
        };
        V3[] centres = [new(-8, 0, -8), new(0, .1, -8), new(8, 0, -8), new(-8, .1, 8), new(0, 0, 8), new(8, .1, 8)];
        var project = new ProjectData { Settings = new Settings { BundleIterations = 12, ComputeBackend = ComputeBackend.Cpu } };
        var truth = new List<CameraPose>();
        var attitude = new Attitude { Pitch = -89 };
        foreach (var centre in centres)
        {
            var photo = new Photo
            {
                Id = $"nadir-{truth.Count}",
                Width = 1200,
                Height = 900,
                FocalPixels = 730,
                Gps = GeographicCoordinates.FromLocal(centre, origin),
                Attitude = attitude
            };
            project.Images.Add(photo);
            truth.Add(new CameraPose
            {
                ImageId = photo.Id,
                Centre = centre.Array,
                Rotation = CameraGeometry.AttitudeRotation(attitude)
            });
        }

        var random = new Random(3049);
        var points = Enumerable.Range(0, 200).Select(_ =>
            new V3(random.NextDouble() * 26 - 13, -41 + random.NextDouble() * 3, random.NextDouble() * 24 - 12)).ToArray();
        var pixels = project.Images.Select((photo, index) => points.Select(point =>
            CameraGeometry.Project(photo, truth[index], point)![..2]).ToArray()).ToArray();
        var pairs = new List<ImagePair>();
        for (var first = 0; first < truth.Count; first++)
        {
            for (var second = first + 1; second < truth.Count; second++)
            {
                pairs.Add(new ImagePair
                {
                    A = truth[first].ImageId,
                    B = truth[second].ImageId,
                    Matches = Enumerable.Range(0, points.Length).Select(index =>
                        new Match { A = pixels[first][index], B = pixels[second][index] }).ToList()
                });
            }
        }

        var scene = reconstructor.Align(project, pairs, default);
        Check(scene.Warnings.Any(warning => warning.StartsWith("Near-nadir camera alignment", StringComparison.Ordinal)),
            "The nadir seed was not accepted");
        Check(scene.Cameras.Count == centres.Length && scene.Unplaced.Count == 0, "The nadir solve lost surveyed cameras");
        Check(scene.Bundle!.FinalMedianError < .05, "The nadir solve did not verify the camera geometry against image matches");
        Check(scene.Cameras.All(pose => Math.Abs(pose.FocalPixels - 730) < 5), "The nadir solve drifted off the imported calibration");
    }

    private void OverlapRecovery()
    {
        var photos = new Dictionary<string, Photo>();
        var truth = new List<CameraPose>();
        var drifted = new List<CameraPose>();
        var random = new Random(35);
        var identity = new CameraPose();
        var rotation = new CameraOverlapFrame(identity).Rotate(new V3(.07, .3, .03)).ToPose(identity).Rotation;
        var positions = new V3[12];
        for (var index = 0; index < positions.Length; index++)
        {
            var id = $"camera-{index}";
            var centre = new V3(index * .9, Math.Sin(index), Math.Cos(index * .4) * 1.5);
            photos.Add(id, new Photo { Id = id, Width = 1000, Height = 700, FocalPixels = 800 });
            truth.Add(new CameraPose { ImageId = id, Centre = centre.Array, FocalPixels = 800 });
            positions[index] = centre + new V3(random.NextDouble() * .4 - .2, random.NextDouble() * .4 - .2, 0);
            var misregistered = index >= 6;
            drifted.Add(new CameraPose
            {
                ImageId = id,
                Centre = misregistered ? (CameraGeometry.Rotate(rotation, centre) + new V3(4, 1, 1)).Array : centre.Array,
                Rotation = misregistered ? rotation : identity.Rotation,
                FocalPixels = 800
            });
        }

        var points = Enumerable.Range(0, 100).Select(_ =>
            new V3(1 + random.NextDouble() * 8, random.NextDouble() * 6 - 3, 15 + random.NextDouble() * 18)).ToArray();
        var pairs = new List<ImagePair>();
        for (var left = 0; left < truth.Count; left++)
        {
            for (var right = left + 1; right < truth.Count; right++)
            {
                if (left < 6 && right >= 6 && right - left > 3)
                {
                    continue;
                }

                var a = truth[left];
                var b = truth[right];
                pairs.Add(new ImagePair
                {
                    A = a.ImageId,
                    B = b.ImageId,
                    Matches = points.Select(point => new Match
                    {
                        A = CameraGeometry.Project(photos[a.ImageId], a, point)![..2],
                        B = CameraGeometry.Project(photos[b.ImageId], b, point)![..2]
                    }).ToList()
                });
            }
        }

        var overlaps = CameraOverlapRefiner.Gather(drifted, photos, pairs, default);
        var original = CameraOverlapRefiner.Errors(overlaps, drifted);
        Check(CameraOverlapRefiner.HasConflictingOverlaps(original), "Bad cross-group overlaps should trigger recovery");
        Check(!CameraOverlapRefiner.HasConflictingOverlaps(CameraOverlapRefiner.Errors(overlaps, truth)),
            "Consistent overlaps should skip recovery");
        var weights = Enumerable.Repeat(2.0, positions.Length).ToArray();
        var repaired = CameraOverlapRefiner.Refine(drifted, overlaps, positions, weights, default);
        var errors = CameraOverlapRefiner.Errors(overlaps, repaired);
        Check(CameraOverlapRefiner.ImprovesOverlaps(original, errors), "Repair should preserve stable overlaps and reconnect the groups");
        Check(errors.Max() < 1, $"Every overlap should fit within one pixel, found {errors.Max():F2}");
        Check(drifted[6].Rotation.SequenceEqual(rotation), "Proposing camera poses must preserve the input scene");
    }

    private void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
