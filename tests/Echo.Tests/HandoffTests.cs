using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Echo.DenseCloud;
using Echo.Handoff;
using Echo.Pipeline.Exporting;
using Echo.Models;
using Echo.Projects;
using SkiaSharp;

namespace Echo.Tests;

public sealed class HandoffTests
{
    private readonly IProjectStoreFactory stores;
    private readonly Echo.Host.IHostClient host;
    private readonly IHandoffServer server;
    private readonly MobileReviewFixture fixture;
    private readonly IHandoffReviews reviews;
    private readonly IPlyWriter ply;
    private readonly ICloudBuilder clouds;

    public HandoffTests(IProjectStoreFactory stores, IHandoffServer server, MobileReviewFixture fixture, IHandoffReviews reviews,
        IPlyWriter ply, ICloudBuilder clouds, Echo.Host.IHostClient host)
    {
        this.host = host;
        this.ply = ply;
        this.clouds = clouds;
        this.stores = stores;
        this.server = server;
        this.fixture = fixture;
        this.reviews = reviews;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("IPv6 hotspot pairing omits CLAT and interface-local addresses", VerifyHotspot);
        tests.Run("Mobile HTTPS handoff authenticates, verifies, imports and safely retries photographs", () => VerifyAsync().GetAwaiter().GetResult());
        tests.Run("A verified mobile batch saves one snapshot and returns receipts in request order", VerifyBatch);
        tests.Run("Quality statistics recompute final residuals and count disconnected cameras", VerifyQualityStatistics);
        tests.Run("An active mobile preview samples only committed stages under the worker lease", VerifyActivePreview);
        tests.Run("Mobile reviews bound sparse points and isolate saved project artifacts", VerifyReview);
    }

    private void VerifyHotspot()
    {
        var hotspot = new[] { "192.0.0.2", "169.254.64.103", "fe80::1%15", "::1", "2001:db8::a", "2001:db8::a" }
            .Select(IPAddress.Parse);
        var urls = HandoffAddresses.Format(hotspot, 49701);
        Check(urls.SequenceEqual(["https://[2001:db8::a]:49701"]), "The phone needs a usable bracketed IPv6 address");
        var dual = HandoffAddresses.Format(hotspot.Append(IPAddress.Parse("192.168.1.4")), 49701);
        Check(dual.SequenceEqual(["https://192.168.1.4:49701", urls[0]]), "Keep existing LAN pairing on dual-stack Wi-Fi");
    }

    private async Task VerifyOutputSync(HttpClient client, IProjectStore store)
    {
        var catalog = await client.GetFromJsonAsync<HandoffOutputCatalog>("v1/outputs")
            ?? throw new InvalidOperationException("Missing output catalogue");
        var output = new ProjectArtifact { Name = "North wall", Settings = new Settings { FaceLimit = 80000 } };
        output.Filters.Add(new ProjectArtifactFilter { Kind = "imageSet", ImageSets = ["Drone"] });
        catalog.Settings.FeatureLimit = 1800;
        var changes = new HandoffOutputChanges(catalog.ProjectId, catalog.Revision, catalog.Settings, [output], []);
        using var response = await client.PutAsJsonAsync("v1/outputs", changes);
        Check(response.IsSuccessStatusCode, "Metadata can sync without any photos");
        var saved = store.Load();
        var added = saved.Catalog.Artifacts.Single(item => item.Id == output.Id);
        Check(added.Settings?.FaceLimit == 80000 && saved.Settings.FeatureLimit == 1800, "Project and output settings survive sync");
        Check(added.Filters.Single().ImageSets.Single() == "Drone", "Filters survive sync");
        using var stale = await client.PutAsJsonAsync("v1/outputs", changes);
        Check(stale.StatusCode == HttpStatusCode.Conflict, "Stale sync cannot overwrite desktop edits");
        output.ImageIds = ["missing"];
        using var invalid = await client.PutAsJsonAsync("v1/outputs", changes with
        {
            Revision = saved.Revision
        });
        Check(invalid.StatusCode == HttpStatusCode.BadRequest && store.Load().Revision == saved.Revision, "Invalid references roll back");
    }

    private async Task VerifyTerrain(HttpClient client, IProjectStore store)
    {
        var path = store.PathFor("ground.asc");
        var header = "ncols 10\nnrows 10\nxllcorner -0.005\nyllcorner 0\ncellsize 0.001\nNODATA_value -999999\n";
        var rows = Enumerable.Repeat(string.Join(" ", Enumerable.Repeat("123", 10)), 10);
        File.WriteAllText(path, header + string.Join("\n", rows) + "\n");
        File.WriteAllText(Path.ChangeExtension(path, ".prj"),
            "GEOGCS[\"WGS 84\",DATUM[\"WGS_1984\",SPHEROID[\"WGS 84\",6378137,298.257223563]],PRIMEM[\"Greenwich\",0],UNIT[\"degree\",0.0174532925199433]]");
        var source = new ProjectDemSource { Id = "hill", Name = "Hill", Source = path, VerticalDatum = "AHD" };
        var saved = store.Edit(data => data.Catalog.DemSources.Add(source));
        var track = new HandoffTrack("Trail", [[new HandoffTrackPoint(.004, 0, null), new HandoffTrackPoint(.006, 0, null)]]);
        var update = new HandoffOutputChanges(saved.Id, saved.Revision, null, [], [], "absent", track);
        using var response = await client.PutAsJsonAsync("v1/outputs", update);
        Check(response.IsSuccessStatusCode, "A planned track syncs before capture");
        var dem = await client.GetFromJsonAsync<HandoffDem>("v1/dem?sourceId=hill&area=track")
            ?? throw new InvalidOperationException("Missing DEM");
        Check(dem.Samples.Length == 512 * 512 * 4 && dem.VerticalDatum == "AHD", "A bounded DEM includes its vertical datum");
        Check(System.Buffers.Binary.BinaryPrimitives.ReadSingleLittleEndian(dem.Samples) == 123, "DEM preserves terrain elevations");
        using var unknown = await client.GetAsync("v1/dem?sourceId=unknown&area=track");
        Check(unknown.StatusCode == HttpStatusCode.BadRequest, "Only project DEM sources can be exported");
    }

    private void VerifyBatch()
    {
        var directory = Directory.CreateTempSubdirectory("echo-handoff-batch-");
        try
        {
            var store = stores.Open(directory.FullName);
            store.Init("Batch destination");
            var project = store.Load();
            var entries = new List<VerifiedPhotoImport>();
            using var bitmap = new SKBitmap(32, 32);
            foreach (var colour in new[] { SKColors.Red, SKColors.Green, SKColors.Red, SKColors.Blue })
            {
                bitmap.Erase(colour);
                using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100);
                var bytes = encoded.ToArray();
                var path = store.PathFor($"photo-{entries.Count}.png");
                File.WriteAllBytes(path, bytes);
                var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
                entries.Add(new VerifiedPhotoImport(new PhotoImportEntry(path, "Mobile Test"), hash));
            }

            var saved = store.ImportVerified(project.Id, entries);
            Check(saved.Select(photo => photo.Hash).SequenceEqual(entries.Select(entry => entry.Sha256)), "Duplicate receipts must match their original requests");
            var result = store.Load();
            Check(result.Images.Count == 3 && result.Revision == project.Revision + 3, "Each unique photo advances the journal");
            Check(!File.Exists(store.PathFor($"revisions/{project.Revision + 1:D6}.bin")), "Intermediate revisions must not be written");
            Check(File.Exists(store.PathFor($"revisions/{result.Revision:D6}.bin")), "The final batch snapshot must be committed");
        }
        finally
        {
            directory.Delete(true);
        }
    }

    private void VerifyQualityStatistics()
    {
        var project = new ProjectData
        {
            Images = new[] { "a", "b", "c", "d" }.Select(id => new Photo
            {
                Id = id,
                Name = id + ".jpg",
                Width = 1000,
                Height = 1000,
                FocalPixels = 1000
            }).ToList()
        };
        var scene = new ReconstructionScene
        {
            Cameras = [new CameraPose { ImageId = "a", FocalPixels = 1000 },
                new CameraPose { ImageId = "b", Centre = [1, 0, 0], FocalPixels = 1000 },
                new CameraPose { ImageId = "d", Centre = [2, 0, 0], FocalPixels = 1000 }],
            Points = [new CloudPoint { Position = [0, 0, 10], ImageA = "a", ImageB = "b", PixelA = [502, 500], PixelB = [404, 500], Error = 999 }]
        };
        var quality = ReconstructionQualityAnalyzer.Analyze(project, scene);
        Check(quality.EvaluatedObservations == 2 && quality.ErrorHistogram.Sum() == 2, "Only valid recorded observations enter the histogram");
        Check(Math.Abs(quality.MedianReprojectionError!.Value - 3) < 0.00001, "Residuals are recomputed from final geometry, not stale triangulation errors");
        Check(Math.Abs(quality.P95ReprojectionError!.Value - 3.9) < 0.00001, "Percentiles interpolate correctly");
        Check(quality.ConnectedComponents == 2 && quality.ConnectionCount == 1, "Isolated registered cameras are separate components");
        Check(quality.Photos.Single(photo => photo.Id == "c").Registered == false, "Unregistered photos remain reportable");
        Check(quality.Photos.Single(photo => photo.Id == "d").MedianError == null, "Missing observations are not reported as zero error");
    }

    private async Task VerifyAsync()
    {
        var directory = Directory.CreateTempSubdirectory("echo-handoff-test-");
        using var cancellation = new CancellationTokenSource();
        Task? hosting = null;
        try
        {
            var store = stores.Open(directory.FullName);
            store.Init("Mobile destination");
            var ready = new TaskCompletionSource<HandoffPairing>(TaskCreationOptions.RunContinuationsAsynchronously);
            var updates = new System.Collections.Concurrent.ConcurrentQueue<HandoffProgress>();
            hosting = server.RunAsync(directory.FullName, pairing => ready.SetResult(pairing), cancellation.Token, updates.Enqueue);
            await Task.WhenAny(hosting, ready.Task).WaitAsync(TimeSpan.FromSeconds(20));
            if (hosting.IsCompleted)
            {
                await hosting;
            }

            var pairing = await ready.Task.WaitAsync(TimeSpan.FromSeconds(1));
            var address = new UriBuilder(pairing.Addresses[0]) { Host = "127.0.0.1" }.Uri;
            using var handler = new HttpClientHandler();
            handler.ServerCertificateCustomValidationCallback = (_, certificate, _, _) => certificate != null
                && Convert.ToHexStringLower(SHA256.HashData(certificate.RawData)) == pairing.CertificateSha256;
            using var client = new HttpClient(handler) { BaseAddress = address };
            using var denied = await client.GetAsync("v1/project");
            Check(denied.StatusCode == HttpStatusCode.Unauthorized, "Unpaired requests are rejected");
            using var deniedStart = await client.PostAsync("v1/processing?jobId=" + Guid.NewGuid(), null);
            Check(deniedStart.StatusCode == HttpStatusCode.Unauthorized, "Unpaired processing requests are rejected");
            using var deniedPreview = await client.GetAsync("v1/processing/preview?jobId=" + Guid.NewGuid());
            Check(deniedPreview.StatusCode == HttpStatusCode.Unauthorized, "Unpaired preview requests are rejected");
            using var deniedPhotos = await client.GetAsync("v1/photos");
            Check(deniedPhotos.StatusCode == HttpStatusCode.Unauthorized, "Unpaired photo listing is rejected");
            Check(updates.IsEmpty, "Unpaired requests must not show sync activity");
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", pairing.Token);
            var remote = await client.GetFromJsonAsync<HandoffProject>("v1/project");
            Check(remote?.Id == store.Load().Id, "Pairing identifies the selected project");
            await VerifyOutputSync(client, store);
            await VerifyTerrain(client, store);
            var idle = await client.GetFromJsonAsync<HandoffProcessingStatus>("v1/processing");
            Check(idle?.State == "idle" && idle.ProjectId == remote!.Id, "Processing status identifies the paired project");
            using var stalePreview = await client.GetAsync("v1/processing/preview?jobId=" + Guid.NewGuid());
            Check(stalePreview.StatusCode == HttpStatusCode.Conflict, "Idle receivers cannot expose saved runs through previews");
            using var invalidJob = await client.PostAsync("v1/processing?jobId=invalid", null);
            Check(invalidJob.StatusCode == HttpStatusCode.BadRequest, "Invalid job identifiers cannot start work");
            using var staleCancel = await client.DeleteAsync("v1/processing?jobId=" + Guid.NewGuid());
            Check(staleCancel.StatusCode == HttpStatusCode.Conflict, "Stale cancellation cannot affect another job");
            using var bitmap = new SKBitmap(32, 32);
            bitmap.Erase(SKColors.Coral);
            using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            var bytes = encoded.ToArray();
            var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
            using var mismatch = await UploadAsync(client, bytes, new string('0', 64));
            Check(mismatch.StatusCode == HttpStatusCode.BadRequest && store.Load().Images.Count == 0, "Corrupt transfers do not enter the project");
            using (var runLease = store.Lock("run"))
            {
                using var busy = await UploadAsync(client, bytes, hash);
                Check(busy.StatusCode == HttpStatusCode.Conflict, "Active reconstruction prevents mobile import");
            }

            using var first = await UploadAsync(client, bytes, hash);
            Check(first.IsSuccessStatusCode, "Original photo is imported");
            var receipt = await first.Content.ReadFromJsonAsync<HandoffReceipt>();
            Check(receipt?.Sha256 == hash && receipt.ProjectId == store.Load().Id, "Receipt verifies the original and destination");
            using var retry = await UploadAsync(client, bytes, hash);
            Check(retry.IsSuccessStatusCode && store.Load().Images.Count == 1, "Lost-response retries do not duplicate photos");
            Check(store.Load().Images[0].Sets.Contains("Mobile Field test"), "Capture grouping survives import");
            var received = await client.GetFromJsonAsync<HandoffReceived>("v1/photos/received?set=Field%20test");
            Check(received?.ProjectId == store.Load().Id && received.Hashes.SequenceEqual([hash]), "Resume confirms the uploaded photo");
            Check(updates.Any(update => update.ActiveUploads > 0), "The receiver reports in-flight photos");
            var lastUpload = updates.Last(update => update.Activity == "upload" && update.ActiveUploads == 0);
            Check(lastUpload.ConfirmedPhotos == 1 && lastUpload.FailedUploads == 2, "Only unique confirmed photos count after retries");
            Check(lastUpload.ReceivedBytes == 4L * bytes.Length, "Received bytes include failed attempts and retries");
            var otherSet = await client.GetFromJsonAsync<HandoffReceived>("v1/photos/received?set=Other");
            Check(otherSet?.Hashes.Length == 0, "A different capture still needs its set membership");
            var catalog = await client.GetFromJsonAsync<HandoffPhotoCatalog>("v1/photos");
            Check(catalog?.ProjectId == store.Load().Id && catalog.Photos.Count == 1, "Photo catalogue works before processing");
            var originalPhoto = catalog!.Photos[0];
            Check(originalPhoto.Sha256 == hash && originalPhoto.Bytes == bytes.Length
                && originalPhoto.Sets.Contains("Mobile Field test"), "Original metadata and capture groups are preserved");
            var thumbnail = await client.GetByteArrayAsync("v1/photos/" + originalPhoto.Id + "/thumbnail");
            Check(thumbnail.Length > 0, "Import catalogue exposes a thumbnail");
            var downloaded = await client.GetByteArrayAsync("v1/photos/" + originalPhoto.Id + "/original");
            Check(downloaded.SequenceEqual(bytes), "Desktop-to-mobile original is byte-for-byte identical");
            using var unknownPhoto = await client.GetAsync("v1/photos/missing/original");
            Check(unknownPhoto.StatusCode == HttpStatusCode.BadRequest, "Unlisted original identifiers are rejected");
            var originalPath = store.PathFor("sources/" + originalPhoto.Id + ".original.png");
            var savedOriginal = originalPath + ".backup";
            File.Move(originalPath, savedOriginal);
            var missingCatalog = await client.GetFromJsonAsync<HandoffPhotoCatalog>("v1/photos");
            Check(missingCatalog!.Photos[0].UnavailableReason != null, "Missing originals are reported, not replaced by previews");
            File.CreateSymbolicLink(originalPath, savedOriginal);
            using var linkedPhoto = await client.GetAsync("v1/photos/" + originalPhoto.Id + "/original");
            Check(linkedPhoto.StatusCode == HttpStatusCode.BadRequest, "Symlinked originals cannot escape the transfer boundary");
            File.Delete(originalPath);
            File.Move(savedOriginal, originalPath);
            var jobId = Guid.NewGuid().ToString();
            using var start = await client.PostAsync("v1/processing?jobId=" + jobId, null);
            Check(start.IsSuccessStatusCode, "Authenticated processing request is accepted");
            var status = await client.GetFromJsonAsync<HandoffProcessingStatus>("v1/processing");
            Check(status?.State == "queued", "The phone sees the actual host state");
            using var duplicate = await client.PostAsync("v1/processing?jobId=" + jobId, null);
            var repeated = await duplicate.Content.ReadFromJsonAsync<HandoffProcessingStatus>();
            Check(repeated?.JobId == jobId && repeated.State == "queued", "Repeated requests reuse the job");
            var submitted = host.Jobs().Single(job => job.MobileProjectId == store.Load().Id);
            Check(submitted.Project == store.ProjectFile && submitted.Id == jobId, "Host receives the paired project");
            Check(submitted.Arguments.Contains("--revision") && submitted.Arguments.Contains("--headless"), "Host pins the input revision");
            using var second = await client.PostAsync("v1/processing?jobId=" + Guid.NewGuid(), null);
            Check(second.StatusCode == HttpStatusCode.Conflict, "Concurrent phone jobs are rejected");
            using var cancel = await client.DeleteAsync("v1/processing?jobId=" + jobId);
            Check((await cancel.Content.ReadFromJsonAsync<HandoffProcessingStatus>())?.State == "cancelled", "Cancel reaches the host");

            using var badExtension = await UploadAsync(client, bytes, hash, "../png");
            Check(badExtension.StatusCode == HttpStatusCode.BadRequest, "Filename traversal is rejected");
            store.Edit(project => project.Id = "replacement-project");
            using var staleResume = await client.GetAsync("v1/photos/received?set=Field%20test");
            Check(staleResume.StatusCode == HttpStatusCode.Conflict, "A replaced project cannot confirm uploads");
            using var replaced = await UploadAsync(client, bytes, hash);
            Check(replaced.StatusCode == HttpStatusCode.Conflict, "Replacing the destination requires a new pairing");
        }
        finally
        {
            cancellation.Cancel();
            if (hosting != null)
            {
                await hosting;
            }

            directory.Delete(recursive: true);
        }
    }

    private void VerifyActivePreview()
    {
        var directory = Directory.CreateTempSubdirectory("echo-handoff-preview-");
        try
        {
            var root = directory.FullName;
            var store = stores.Open(root);
            store.Init("Active preview");
            using var lease = store.Lock("run");
            var run = new RunData { Id = Guid.NewGuid().ToString("N"), Snapshot = store.Load() };
            var project = run.Snapshot.Id;
            HandoffReview Read() => reviews.Preview(root, project, run.Id, CancellationToken.None);
            store.SaveRun(run);
            var stage = "artifacts/alignment/test";
            Directory.CreateDirectory(store.PathFor(stage));
            var positions = Enumerable.Range(0, 8100).Select(i => new double[] { i, 2, 3 }).ToArray();
            ply.Write(store.PathFor(stage + "/points.ply"), positions);
            Check(Read().Points.Count == 0, "Uncommitted artifacts remain hidden");
            run.Artifacts["alignment"] = stage;
            store.SaveRun(run);
            var sparse = Read();
            Check(sparse.Points.Count == 4096 && sparse.Points.Last()[0] > 8000, "Sampling spans the complete alignment");
            Reject(() => reviews.Preview(root, "other", run.Id, CancellationToken.None));
            Reject(() => reviews.Preview(root, project, "../escape", CancellationToken.None));

            var dense = "artifacts/cloud/test";
            Directory.CreateDirectory(store.PathFor(dense));
            clouds.Write(store.PathFor(dense + "/cloud.ply"), new DenseCloudData
            {
                Samples = [new DenseSample(1, 2, 3, 0, 0, 0, 0, 1), new DenseSample(4, 5, 6, 0, 0, 0, 0, 1)]
            });
            run.Artifacts["cloud"] = dense;
            store.SaveRun(run);
            var cloud = Read();
            Check(cloud.CompletedStages.Single() == "cloud" && cloud.Points.Last()[2] == 6, "Dense vertex stride survives sampling");

            var mesh = "artifacts/mesh/test";
            Directory.CreateDirectory(store.PathFor(mesh));
            var path = store.PathFor(mesh + "/mesh.ply");
            ply.Write(path, [[0, 0, 0], [1, 0, 0], [0, 1, 0]], [[0, 1, 2]]);
            run.Artifacts["mesh"] = mesh;
            store.SaveRun(run);
            Check(Read().Points.Count == 3, "Mesh sampling excludes faces");
            File.Delete(path);
            File.CreateSymbolicLink(path, store.PathFor(stage + "/points.ply"));
            Reject(() => Read());
            run.Status = "completed";
            store.SaveRun(run);
            Reject(() => Read());
        }
        finally
        {
            directory.Delete(true);
        }
    }

    private void VerifyReview()
    {
        var directory = Directory.CreateTempSubdirectory("echo-mobile-review-");
        try
        {
            var run = fixture.Create(directory.FullName);
            var projectId = run.Snapshot.Id;
            var review = reviews.Review(directory.FullName, projectId, run.Id);
            Check(review.PointPhotos?.Count == review.Points.Count, "Photo provenance stays aligned with sampled points");
            Check(review.Points.Count == 20000, "Sparse previews have a bounded point count");
            Check(review.Cameras.Count == 1 && review.Photos.Count == 2, "Camera poses and snapshot photographs survive");
            Check(review.Cameras.Single().FocalPixels == 640, "Mobile reviews retain the desktop camera focal length");
            Check(review.Photos.Count(photo => !photo.Placed) == 1, "Unregistered photographs remain visible");
            Check(review.ModelBytes > 0 && review.ModelSha256?.Length == 64, "Download has a size and checksum");
            var model = reviews.Model(directory.FullName, projectId, run.Id);
            Check(Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(model))) == review.ModelSha256, "Checksum identifies the returned model");
            Check(reviews.Thumbnail(directory.FullName, projectId, run.Id, review.Photos[0].Id).Length > 0, "Source preview can be returned");
            fixture.SaveConnectedAlignment(directory.FullName, run);
            var connected = reviews.Review(directory.FullName, projectId, run.Id);
            Check(connected.Quality is { SparsePoints: 1_000_001, ConnectedComponents: 1, ConnectionCount: 1 },
                "A camera link beyond the display sample still connects the full reconstruction");
            Check(connected.Points.Count == 20000 && connected.PointPhotos!.All(ids => ids.Length == 0),
                "Only displayed points and their support are sampled");

            Reject(() => reviews.Review(directory.FullName, projectId, "../escape"));
            Reject(() => reviews.Thumbnail(directory.FullName, projectId, run.Id, "missing"));
            Reject(() => reviews.Runs(directory.FullName, "different-project"));
            File.Delete(model);
            File.CreateSymbolicLink(model, Path.Combine(directory.FullName, "fixture.jpg"));
            Reject(() => reviews.Model(directory.FullName, projectId, run.Id));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private void Reject(Action action)
    {
        try
        {
            action();
        }
        catch (Echo.Models.EchoException)
        {
            return;
        }

        throw new InvalidOperationException("Unsafe review request was accepted");
    }

    private async Task<HttpResponseMessage> UploadAsync(HttpClient client, byte[] bytes, string hash, string extension = "png")
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "v1/photos?set=Field%20test");
        request.Headers.Add("X-Echo-Sha256", hash);
        request.Headers.Add("X-Echo-Extension", extension);
        request.Content = new ByteArrayContent(bytes);
        return await client.SendAsync(request);
    }
}
