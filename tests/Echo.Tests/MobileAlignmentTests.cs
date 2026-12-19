using System.Text.Json;
using Echo.Mobile;
using Echo.Models;

namespace Echo.Tests;

public sealed class MobileAlignmentTests
{
    private readonly MobileAlignmentFixture fixture;
    private readonly MobileEngineComposition composition;

    public MobileAlignmentTests(MobileAlignmentFixture fixture, MobileEngineComposition composition)
    {
        this.fixture = fixture;
        this.composition = composition;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Mobile surface extraction retries only degenerate cells within bounded depth", CompletionRetry);
        tests.Run("Incremental mobile runs reuse checkpoints and invalidate changed inputs", Incremental);
        tests.Run("Guidance displays only descriptor-matched lines agreeing with the image warp", MatchedLines);
        tests.Run("Ghost overlay fits perspective while rejecting outliers and unrelated views", GhostWarp);
        tests.Run("Capture guidance compares real features, detects movement, and bounds references", Guidance);
        tests.Run("Guidance preserves 640-pixel detail and rejects unrelated images", GuidanceResolution);
        tests.Run("Mobile preview reconstructs reduced photos with Echo and saves compatible output", Reconstruct);
        tests.Run("Mobile preview rejects 41 photos before reading files", TooManyPhotos);
        tests.Run("Mobile preview rejects incomplete and oversized prepared images", InvalidInputs);
        tests.Run("Thermal pacing reduces parallel work and supports cancellation", ThermalPacing);
        tests.Run("Mobile paused jobs can resume and cancel without deadlock", Pause);
        tests.Run("Mobile preview cancels without publishing a result", Cancel);
        tests.Run("Mobile higher detail settings reach the actual subsystem settings and reject unsafe limits", Settings);
        tests.Run("Mobile full reconstruction exports an actual textured mesh", ReconstructModel);
    }

    private void CompletionRetry()
    {
        var progress = new List<string>();
        var native = new RecordingPoissonWorker(depth => depth > 6 ? new EchoException("Edge not set: 134 / 256", 5) : null);
        var worker = new MobilePoissonWorker(native);
        worker.Execute("input", "output", 8, default, progress.Add);
        Check(native.Depths.SequenceEqual([8, 7, 6]) && progress.Count == 2, "Extraction must retry at successively coarser depths and report it.");
        var failing = new RecordingPoissonWorker(_ => new EchoException("Out of disk space", 5));
        try
        {
            new MobilePoissonWorker(failing).Execute("input", "output", 8, default);
            throw new InvalidOperationException("Unrelated errors must escape the retry policy.");
        }
        catch (EchoException)
        {
            Check(failing.Depths.SequenceEqual([8]), "Unrelated failures must not be retried.");
        }
        using var cancellation = new CancellationTokenSource();
        var interrupted = new RecordingPoissonWorker(_ => new EchoException("Edge not set:", 5));
        try
        {
            new MobilePoissonWorker(interrupted).Execute("input", "output", 8, cancellation.Token, _ => cancellation.Cancel());
            throw new InvalidOperationException("Cancelled completion retried.");
        }
        catch (OperationCanceledException)
        {
            Check(interrupted.Depths.SequenceEqual([8]), "Cancellation must stop retries immediately.");
        }
    }

    private void Incremental()
    {
        InDirectory(directory =>
        {
            var request = fixture.Create(directory);
            request.Settings.LocalReconstruction = true;
            request.CacheDirectory = Path.Combine(directory, "cache");
            var photos = request.Photos.ToList();
            request.Photos = photos.Take(4).ToList();
            var first = RunPreview(request);
            Check(first.Reuse.FeaturePhotos == 0 && first.Reuse.Alignment == "rebuilt", "First run must build its inputs.");
            var repeat = RunPreview(request);
            Check(repeat.Reuse.FeaturePhotos == 4 && repeat.Reuse.MatchedPairs == 6 && repeat.Reuse.Alignment == "reused",
                "A new engine must reuse the persisted features, pairs and alignment.");
            Check(first.RunId != repeat.RunId && first.Cameras.Count == repeat.Cameras.Count, "Runs must remain separate.");
            request.Photos = photos;
            var extended = RunPreview(request);
            Check(extended.Reuse.FeaturePhotos == 4 && extended.Reuse.MatchedPairs == 6, "Only the added image and its pairs should be computed.");
            Check(extended.Reuse.Alignment == "extended" && extended.Cameras.Count > first.Cameras.Count,
                "The added camera must extend the saved alignment.");
            request.FinalRefinement = true;
            var refined = RunPreview(request);
            Check(refined.Reuse.Alignment == "refined" && refined.Reuse.FeaturePhotos == 5, "Final refinement must rebuild geometry but retain feature reuse.");
            request.FinalRefinement = false;
            request.Settings.FeatureLimit += 100;
            var changed = RunPreview(request);
            Check(changed.Reuse.FeaturePhotos == 0 && changed.Reuse.MatchedPairs == 0 && changed.Reuse.Alignment == "rebuilt",
                "Changing extraction settings must invalidate every dependent alignment input.");
            request.Photos = photos.Take(4).ToList();
            var removed = RunPreview(request);
            Check(removed.Reuse.FeaturePhotos == 4 && removed.Reuse.Alignment == "rebuilt", "Removed photos must never remain in the saved alignment.");
            Check(removed.Cameras.All(camera => request.Photos.Any(photo => photo.Id == camera.ImageId)), "A removed camera leaked into the result.");
            File.WriteAllText(Path.Combine(request.CacheDirectory, "alignment.json"), "incomplete");
            var recovered = RunPreview(request);
            Check(recovered.Reuse.Alignment == "rebuilt" && recovered.Reuse.FeaturePhotos == 4, "A damaged checkpoint must safely rebuild.");
            request.Photos.Reverse();
            var reordered = RunPreview(request);
            Check(reordered.Reuse.Alignment == "rebuilt" && reordered.Reuse.FeaturePhotos == 4,
                "Changing photo order changes the matching window and must not reuse the old alignment.");
        });
    }

    private MobilePreview RunPreview(MobileAlignmentRequest request)
    {
        var originalDirectory = request.InputDirectory;
        var runDirectory = Path.Combine(originalDirectory, "run-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(runDirectory);
        foreach (var photo in request.Photos)
        {
            foreach (var suffix in new[] { ".jpg", ".gray" })
            {
                File.Copy(Path.Combine(originalDirectory, photo.Id + suffix), Path.Combine(runDirectory, photo.Id + suffix));
            }
        }
        request.InputDirectory = runDirectory;
        request.OutputPath = Path.Combine(runDirectory, "review.json");
        try
        {
            using var job = composition.Create(request);
            job.Start();
            Wait(job);
            Check(job.Status().State == "completed", job.Status().Message);
            var result = JsonSerializer.Deserialize(File.ReadAllText(request.OutputPath), MobileJsonContext.Default.MobilePreview)!;
            Check(result.Quality != null && result.Quality.SparsePoints >= result.Points.Count, "Full sparse statistics are retained with the preview");
            Check(result.Quality!.Photos.All(photo => photo.DetectedFeatures > 0), "Detected feature counts survive mobile processing");
            Check(result.Quality.ProcessingSeconds > 0 && result.Quality.StageSeconds.Count >= 3, "Measured processing and stage times are reportable");
            ValidateTrace(request, result);
            return result;
        }
        finally
        {
            request.InputDirectory = originalDirectory;
        }
    }

    private void MatchedLines()
    {
        var warp = new MobileGuidanceWarp { Matrix = [1, 0, 0.1, 0, 1, 0.05, 0, 0, 1] };
        List<LineMatch> lines =
        [
            new LineMatch { StartA = [20, 30], EndA = [120, 30], StartB = [152, 42], EndB = [52, 42] },
            new LineMatch { StartA = [20, 30], EndA = [120, 30], StartB = [52, 90], EndB = [152, 90] },
            new LineMatch { StartA = [20, 30], EndA = [120, 30], StartB = [200, 42], EndB = [300, 42] }
        ];
        var verified = MobileGuidanceLineVerifier.Verify(lines, warp, 320, 240, 320, 240);
        Check(verified.Count == 1, "Reject lines at the wrong position or with no segment overlap, but allow reversed endpoints.");
        Check(Math.Abs(verified[0].Start.Y - 42.0 / 240) < 0.001, "Expected the live-image segment location.");
        Check(MobileGuidanceLineVerifier.Verify(lines, null, 320, 240, 320, 240).Count == 0, "No aligned lines without a verified image fit.");
    }

    private void GhostWarp()
    {
        List<Match> matches = [];
        var random = new Random(123);
        for (var y = 0; y < 7; y++)
        {
            for (var x = 0; x < 7; x++)
            {
                var u = 0.1 + x * 0.12;
                var v = 0.1 + y * 0.12;
                var divisor = 0.12 * u - 0.08 * v + 1;
                matches.Add(new Match
                {
                    A = [u * 320, v * 240],
                    B = [(0.92 * u + 0.06 * v + 0.04) / divisor * 320,
                        (-0.04 * u + 0.95 * v + 0.03) / divisor * 240]
                });
            }
        }

        for (var index = 0; index < 8; index++)
        {
            matches.Add(new Match
            {
                A = [random.NextDouble() * 320, random.NextDouble() * 240],
                B = [random.NextDouble() * 320, random.NextDouble() * 240]
            });
        }

        var warp = MobileGhostAlignment.Estimate(matches, 320, 240, 320, 240, new Random(419), CancellationToken.None);
        Check(warp != null && warp.InlierCount >= 49 && warp.MedianErrorPixels < 0.01, "Perspective ghost fit was inaccurate.");
        Check(Math.Abs(warp!.Matrix[6] - 0.12) < 0.001 && Math.Abs(warp.Matrix[7] + 0.08) < 0.001, "Perspective distortion was lost.");
        foreach (var match in matches)
        {
            match.B = [random.NextDouble() * 320, random.NextDouble() * 240];
        }

        Check(MobileGhostAlignment.Estimate(matches, 320, 240, 320, 240, new Random(419), CancellationToken.None) == null, "Unrelated views must not produce a ghost.");
        Check(MobileGhostAlignment.Estimate([], 320, 240, 320, 240, new Random(419), CancellationToken.None) == null, "A missing reference must not produce a ghost.");
    }

    private void Guidance()
    {
        InDirectory(directory =>
        {
            var request = fixture.Create(directory);
            var guidance = composition.CreateGuidance();
            var first = GuidancePixels(request, 0);
            var next = GuidancePixels(request, 1);
            var initial = guidance.Analyze(first, 320, 240, true, CancellationToken.None);
            Check(initial.State == "first" && initial.FeatureCount >= 25, $"Initial guidance: {initial.State}, {initial.FeatureCount} features.");
            var stationary = guidance.Analyze(first, 320, 240, false, CancellationToken.None);
            Check(stationary.State == "move" && stationary.MatchCount >= 25 && stationary.Warp != null, "Identical view should request movement.");
            Check(initial.Points.Count == 0 && initial.Lines.Count == 0 && initial.Correspondences.Count == 0 && initial.MatchCount == 0 && initial.MatchQuality == 0, "No matches should be shown before a reference exists.");
            var edged = first.ToArray();
            for (var y = 35; y < 205; y++)
            {
                for (var x = 190; x < 265; x++)
                {
                    edged[y * 320 + x] = (byte)(210 + (y % 19));
                }
            }

            var lineGuidance = composition.CreateGuidance();
            lineGuidance.Analyze(edged, 320, 240, true, CancellationToken.None);
            var lineResult = lineGuidance.Analyze(edged, 320, 240, false, CancellationToken.None);
            Check(lineResult.Lines.Count > 0 && lineResult.Points.Count == 0, "Expected actual detected and matched edge segments, without point dots.");

            Check(stationary.MatchQuality > 0.8, "A strong repeated-view match should have high match quality.");
            var checking = guidance.Analyze(next, 320, 240, false, CancellationToken.None);
            Check(checking.State == "checking" && checking.Points.Count == 0, "Overlap must be stable across two live checks.");
            var overlap = guidance.Analyze(next, 320, 240, false, CancellationToken.None);
            Check(overlap.State == "overlap", $"Expected verified adjacent-view overlap, got {overlap.State} with {overlap.MatchCount} matches.");
            Check(overlap.Correspondences.Count > 0 && overlap.Correspondences.Count <= 36,
                "Verified feature trails must not depend on a ghost warp or matched edge segments.");
            Check(overlap.Points.All(point => point.X >= 0 && point.X <= 1 && point.Y >= 0 && point.Y <= 1), "Overlay coordinates must be normalized.");
            var blank = new byte[320 * 240];
            for (var index = 0; index < 3; index++)
            {
                Check(guidance.Analyze(blank, 320, 240, true, CancellationToken.None).State == "detail", "Blank input should request surface detail.");
            }

            Check(guidance.Analyze(first, 320, 240, false, CancellationToken.None).State == "uncertain", "Old references were not evicted.");
            using var canceled = new CancellationTokenSource();
            canceled.Cancel();
            try
            {
                guidance.Analyze(first, 320, 240, false, canceled.Token);
                throw new InvalidOperationException("Guidance ignored cancellation.");
            }
            catch (OperationCanceledException)
            {
            }
        });
    }

    private void GuidanceResolution()
    {
        InDirectory(directory =>
        {
            var request = fixture.Create(directory);
            var first = File.ReadAllBytes(Path.Combine(directory, request.Photos[0].Id + ".gray"));
            var next = File.ReadAllBytes(Path.Combine(directory, request.Photos[1].Id + ".gray"));
            var guidance = composition.CreateGuidance();
            guidance.Analyze(first, 640, 480, true, CancellationToken.None);
            guidance.Analyze(next, 640, 480, false, CancellationToken.None);
            var overlap = guidance.Analyze(next, 640, 480, false, CancellationToken.None);
            Check(overlap.State == "overlap" && overlap.VerifiedCount >= 12 && overlap.CoveredCells >= 4,
                $"Expected distributed geometric overlap at 640 pixels, got {overlap.State}.");
            var unrelated = new byte[640 * 480];
            new Random(971).NextBytes(unrelated);
            var rejected = guidance.Analyze(unrelated, 640, 480, false, CancellationToken.None);
            Check(rejected.MatchCount == 0 && rejected.Warp == null && rejected.Lines.Count == 0 && rejected.Correspondences.Count == 0,
                "Unrelated texture must not show overlap, a ghost, or matched lines.");
            Check(rejected.State is "uncertain" or "detail", "Unrelated texture was accepted.");
        });
    }

    private byte[] GuidancePixels(MobileAlignmentRequest request, int photoIndex)
    {
        var input = File.ReadAllBytes(Path.Combine(request.InputDirectory, request.Photos[photoIndex].Id + ".gray"));
        var pixels = new byte[320 * 240];
        for (var y = 0; y < 240; y++)
        {
            for (var x = 0; x < 320; x++)
            {
                pixels[y * 320 + x] = input[y * 2 * 640 + x * 2];
            }
        }

        return pixels;
    }

    private void Settings()
    {
        var policy = new MobileProcessingPolicy();
        var options = new MobileProcessingSettings { ImageDimension = 1920, FeatureLimit = 4000, DepthWidth = 640, DepthPlanes = 96, FaceLimit = 250000, TextureSize = 2048, PairWindow = 8 };
        var settings = policy.Settings(options);
        settings.Validate();
        Check(settings.ComputeBackend == ComputeBackend.Auto && settings.DepthBackend == "auto", "Phone processing must allow Metal acceleration.");
        Check(settings.FeatureWidth == 1920 && settings.DepthWidth == 640 && settings.FaceLimit == 250000 && settings.TextureSize == 2048, "Settings were not forwarded.");
        InDirectory(directory =>
        {
            var request = fixture.Create(directory);
            request.Settings.TextureSize = 4096;
            var rejected = false;
            try
            {
                policy.Validate(request);
            }
            catch (EchoException)
            {
                rejected = true;
            }
            Check(rejected, "Phone requests must reject atlases larger than 2K.");
            request.Settings.TextureSize = 2048;
            request.Settings.PhotoLimit = 201;
            using var job = composition.Create(request);
            job.Start();
            Wait(job);
            Check(job.Status().State == "failed" && job.Status().Message.Contains("settings"), "Unsafe settings were accepted.");
        });
    }

    private void Reconstruct()
    {
        InDirectory(directory =>
        {
            var request = fixture.Create(directory);
            request.Settings.LocalReconstruction = true;
            request.Settings.PairWindow = 2;
            foreach (var photo in request.Photos)
            {
                photo.Gps = new GeoPosition { Latitude = -33, Longitude = 151, Altitude = 80 };
                photo.Attitude = new Attitude { Pitch = -30 };
            }
            using var job = composition.Create(request);
            job.Start();
            Wait(job);
            Check(job.Status().State == "completed", job.Status().Message);
            var result = JsonSerializer.Deserialize(File.ReadAllText(request.OutputPath), MobileJsonContext.Default.MobilePreview)!;
            Check(result.PointPhotos?.Count == result.Points.Count && result.PointPhotos.All(ids => ids.Length == 2), "Recorded observation pairs are retained for support inspection.");
            Check(Directory.GetFiles(Path.Combine(directory, "stages", "matching"), "*.json").Length > 0, "Interactive match data is saved.");
            Check(result.Cameras.Count >= 3 && result.Points.Count >= 20, "Too few cameras or points in the preview.");
            Check(result.Photos.Count == 5 && result.ModelBytes == 0 && !result.Georeferenced, "Unexpected preview contract.");
            ValidateTrace(request, result);
            using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "performance-trace.json")));
            var linking = document.RootElement.GetProperty("photoLinking");
            var links = linking.GetProperty("pairs").EnumerateArray().ToArray();
            Check(linking.GetProperty("mode").GetString() == "smart" && links.Length == 10, "Smart linking extends the local sequence.");
            var reasons = links.Select(pair => pair.GetProperty("reasons").EnumerateArray().Select(reason => reason.GetString()).ToArray());
            Check(reasons.Any(values => values.Contains("gps") && values.Contains("frustum") && !values.Contains("sequence")),
                "Local mode must still use spatial metadata to find non-sequential pairs.");
            Check(links.Any(pair => pair.TryGetProperty("inliers", out var count) && count.ValueKind == JsonValueKind.Number && count.GetInt32() > 0),
                "Matched pairs include geometric evidence.");
            Check(!result.Warnings.Any(warning => warning.StartsWith("Phone preview: reduced images, estimated calibration, arbitrary scale.")), "The generic processing note must not assert a scale.");
            Check(result.Warnings.Any(warning => warning.StartsWith("Local reconstruction:")), "Local scale must be disclosed.");
            Check(request.Photos.All(photo => photo.Gps != null), "Local processing must preserve the source GPS metadata.");
            request.Polygon = new GpsPolygon();
            try
            {
                new MobileProcessingPolicy().Validate(request);
                throw new InvalidOperationException("Local reconstruction accepted a GPS polygon.");
            }
            catch (EchoException error) when (error.Message.Contains("Local mode"))
            {
            }
        });
    }

    private void ReconstructModel()
    {
        InDirectory(directory =>
        {
            var request = fixture.Create(directory);
            request.Target = "model";
            request.CacheDirectory = Path.Combine(directory, "cache");
            using var job = composition.Create(request);
            job.Start();
            Wait(job);
            Check(job.Status().State == "completed", job.Status().Message);
            var result = JsonSerializer.Deserialize(File.ReadAllText(request.OutputPath), MobileJsonContext.Default.MobilePreview)!;
            Check(!Directory.EnumerateDirectories(request.InputDirectory, "paging-*").Any(), "Completed model leaked paging scratch.");
            Check(result.TriangleCount > 0 && result.TriangleCount <= 25000, "Expected a bounded surface mesh.");
            Check(result.CompletedStages.Count == 9, "The pipeline did not reach export.");
            ValidateTrace(request, result);
            var path = Path.Combine(directory, "model.glb");
            Check(result.ModelBytes == new FileInfo(path).Length && result.ModelBytes > 1000, "Missing exported model.");
            Check(result.ModelSha256?.Length == 64, "Missing model integrity hash.");
            Check(result.DepthExecutions.Count >= result.Cameras.Count, "Missing actual depth backend reporting.");
            if (Environment.GetEnvironmentVariable("ECHO_REQUIRE_MOBILE_GPU") == "1")
            {
                Check(result.GpuOperations.Contains("Depth") && result.GpuDevices.Count > 0, "No Metal depth execution was recorded.");
                Check(result.DepthExecutions.Sum(execution => execution.AcceleratedSearches) > 0, "No stereo searches ran on the GPU.");
                Check(result.GpuMilliseconds > 0, "No GPU command time was recorded.");
            }
            var stageFolder = Path.Combine(directory, "stages");
            Check(!File.Exists(Path.Combine(stageFolder, "alignment.json")), "The review owns alignment geometry.");
            Check(!Directory.EnumerateFiles(Path.Combine(stageFolder, "matching"), "*.jpg").Any(), "Pairs reuse the prepared photos.");
            foreach (var stage in new[] { "cloud", "fusion" })
            {
                using var input = File.OpenRead(Path.Combine(stageFolder, stage + ".json"));
                var snapshot = JsonSerializer.Deserialize(input, MobileJsonContext.Default.MobilePreview)!;
                var expected = result.CompletedStages.Take(result.CompletedStages.IndexOf(stage) + 1);
                Check(snapshot.CompletedStages.SequenceEqual(expected) && snapshot.Points.Count > 0, "Incorrect saved " + stage + " preview.");
                Check(snapshot.PointPhotos == null && result.PointPhotos?.Count == result.Points.Count, "Stage provenance leaked into alignment.");
            }
            Check(!File.Exists(Path.Combine(stageFolder, "texture.glb")), "Full export must share the textured model.");
            using var packing = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "stages", "texture.json")));
            Check(packing.RootElement.GetProperty("chartCount").GetInt32() > 0, "Missing packed island metrics.");
            Check(packing.RootElement.GetProperty("gutterPixels").GetInt32() > 0, "Missing packing gutter.");
            Check(packing.RootElement.GetProperty("texelsPerWorldUnit").GetDouble() > 0, "Missing texel density.");
            Check(!packing.RootElement.TryGetProperty("uvs", out _), "Atlas metadata must not duplicate mesh UVs.");
            Check(Directory.GetFiles(Path.Combine(directory, "stages", "depth"), "*.png").Length == result.Cameras.Count, "Missing depth maps.");
            var repeat = RunPreview(request);
            Check(repeat.Reuse.DepthMaps == result.Cameras.Count && repeat.Reuse.Alignment == "reused", "Unchanged geometry must reuse every depth map.");
            Check(repeat.DepthExecutions.Count == 0, "Reused maps must not be reported as fresh GPU work.");
            request.Target = "depth";
            var depthOnly = RunPreview(request);
            Check(depthOnly.CompletedStages.SequenceEqual(["features", "matching", "alignment", "depth"]), "Depth target ran later stages.");
            Check(depthOnly.ModelBytes == 0 && depthOnly.Reuse.DepthMaps == result.Cameras.Count, "Depth-only run must reuse cached maps without claiming a model.");
            request.Target = "mesh";
            var meshOnly = RunPreview(request);
            Check(meshOnly.CompletedStages.Last() == "mesh" && meshOnly.ModelBytes == 0, "Mesh target must stop before texture and export.");
            request.Target = "texture";
            var atlas = RunPreview(request);
            var atlasFolder = Path.GetDirectoryName(request.OutputPath)!;
            var exported = File.Exists(Path.Combine(atlasFolder, "model.glb"));
            var stoppedAtTexture = atlas.CompletedStages.Last() == "texture" && atlas.ModelBytes == 0;
            Check(stoppedAtTexture && !exported, "Atlas inspection is independent of export.");
            using (var model = new BinaryReader(File.OpenRead(Path.Combine(atlasFolder, "stages", "texture.glb"))))
            {
                Check(model.ReadUInt32() == 0x46546c67, "Atlas requires a GLB.");
                model.BaseStream.Position = 12;
                var length = model.ReadInt32();
                model.ReadUInt32();
                using var document = JsonDocument.Parse(model.ReadBytes(length));
                var primitive = document.RootElement.GetProperty("meshes")[0].GetProperty("primitives")[0];
                Check(primitive.GetProperty("attributes").TryGetProperty("TEXCOORD_0", out _), "Missing texture coordinates.");
                Check(document.RootElement.GetProperty("images").GetArrayLength() == 1, "Missing baked image.");
            }
            request.Target = "model";
            request.Settings.DepthPlanes += 16;
            var changed = RunPreview(request);
            Check(changed.Reuse.Alignment == "reused" && changed.Reuse.DepthMaps == 0, "Depth settings must rebuild depth without discarding alignment.");
        });
    }

    private void ValidateTrace(MobileAlignmentRequest request, MobilePreview preview)
    {
        using var trace = JsonDocument.Parse(File.ReadAllText(Path.Combine(request.InputDirectory, "performance-trace.json")));
        var summary = trace.RootElement.GetProperty("summary");
        Check(summary.GetProperty("runId").GetString() == preview.RunId, "Trace must belong to this saved run.");
        Check(summary.GetProperty("status").GetString() == "completed", "Trace must use the desktop status contract.");
        var spans = trace.RootElement.GetProperty("spans").EnumerateArray().ToArray();
        var stages = spans.Where(span => span.GetProperty("kind").GetString() == "stage").ToArray();
        Check(stages.Select(span => span.GetProperty("stage").GetString()).SequenceEqual(preview.CompletedStages),
            "Trace must retain every completed stage in processing order, including reused work.");
        Check(stages.All(span => span.GetProperty("durationMilliseconds").GetDouble() > 0), "Missing measured stage durations.");
        var measurements = trace.RootElement.GetProperty("measurements").EnumerateArray().ToArray();
        if (measurements.Any(item => item.GetProperty("name").GetString() == "Bundle attempted iterations"))
        {
            foreach (var operation in new[] { "Verify bundle pairs workers", "Reduce bundle columns workers" })
            {
                var workers = measurements.Where(item => item.GetProperty("name").GetString() == operation).ToArray();
                Check(workers.Length > 0 && workers.All(item => item.GetProperty("maximum").GetDouble() <= MobileProcessingPolicy.MaximumWorkers),
                    $"{operation} must use the mobile worker budget.");
            }
        }

        var elapsed = summary.GetProperty("durationMilliseconds").GetDouble();
        var stageTime = stages.Sum(span => span.GetProperty("durationMilliseconds").GetDouble());
        Check(elapsed >= stageTime, "Sequential stage durations cannot exceed total elapsed time.");
        Check(spans.All(span => span.GetProperty("startMilliseconds").GetDouble() + span.GetProperty("durationMilliseconds").GetDouble() <= elapsed + 1),
            "Trace spans must end within the processing attempt.");
    }

    private void TooManyPhotos()
    {
        var request = new MobileAlignmentRequest { Photos = Enumerable.Range(0, 41).Select(_ => new MobilePhotoInput()).ToList() };
        using var job = composition.Create(request);
        job.Start();
        Wait(job);
        Check(job.Status().State == "failed" && job.Status().Message.Contains("3–40"), "Photo limit was not enforced.");
    }

    private void InvalidInputs()
    {
        InDirectory(directory =>
        {
            var request = fixture.Create(directory);
            File.WriteAllBytes(Path.Combine(directory, request.Photos[0].Id + ".gray"), [0]);
            using var incomplete = composition.Create(request);
            incomplete.Start();
            Wait(incomplete);
            Check(incomplete.Status().State == "failed" && incomplete.Status().Message.Contains("incomplete"), "Truncated image accepted.");
            request.Photos[0].Width = 961;
            using var oversized = composition.Create(request);
            oversized.Start();
            Wait(oversized);
            Check(oversized.Status().State == "failed" && oversized.Status().Message.Contains("960"), "Oversized image accepted.");
        });
    }

    private void ThermalPacing()
    {
        using var pacing = new MobileWorkPacing();
        Check(pacing.LimitWorkers(2) == 2, "Nominal processing must use the requested worker count.");
        pacing.SetDuty(65);
        Check(pacing.LimitWorkers(2) == 1, "Warm processing must limit parallel work.");
        pacing.SetDuty(0);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        try
        {
            pacing.Checkpoint(cancellation.Token);
            throw new InvalidOperationException("A paused checkpoint returned before cancellation.");
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            pacing.SetDuty(100);
        }

        Check(pacing.LimitWorkers(2) == 2, "Recovered processing did not restore the worker count.");
    }

    private void Pause()
    {
        InDirectory(directory =>
        {
            var request = fixture.Create(directory);
            using var job = composition.Create(request);
            job.Pause(true);
            job.Start();
            Check(!job.IsFinished && !File.Exists(request.OutputPath), "Paused job published a result.");
            var remaining = job.RemainingBudget;
            Thread.Sleep(50);
            Check(job.RemainingBudget == remaining, "Cooling consumed the processing budget.");
            job.SetDuty(65);
            Wait(job);
            Check(job.RemainingBudget < remaining, "Reduced-speed processing did not restart the budget.");
            Check(job.Status().State == "completed", job.Status().Message);
            request.OutputPath = Path.Combine(directory, "cancelled.json");
            using var cancelled = composition.Create(request);
            cancelled.Pause(true);
            cancelled.Start();
            cancelled.Cancel();
            Wait(cancelled);
            Check(cancelled.Status().State == "cancelled" && !File.Exists(request.OutputPath), "Paused cancellation did not stop safely.");
        });
    }

    private void Cancel()
    {
        InDirectory(directory =>
        {
            var request = fixture.Create(directory);
            using var job = composition.Create(request);
            job.Cancel();
            job.Start();
            Wait(job);
            Check(job.Status().State == "cancelled" && !File.Exists(request.OutputPath), "Cancelled job published a result.");
        });
    }

    private void Wait(MobileProcessingJob job)
    {
        if (!SpinWait.SpinUntil(() => job.IsFinished, TimeSpan.FromSeconds(330)))
        {
            job.Cancel();
            throw new InvalidOperationException("Mobile job did not stop by its deadline.");
        }
    }

    private void InDirectory(Action<string> action)
    {
        var directory = Path.Combine(Path.GetTempPath(), "echo-mobile-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            action(directory);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }
}
