using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Echo.Handoff;
using Echo.Projects;
using SkiaSharp;

namespace Echo.Tests;

public sealed class HandoffTests
{
    private readonly IProjectStoreFactory stores;
    private readonly IHandoffServer server;
    private readonly MobileReviewFixture fixture;
    private readonly IHandoffReviews reviews;

    public HandoffTests(IProjectStoreFactory stores, IHandoffServer server, MobileReviewFixture fixture, IHandoffReviews reviews)
    {
        this.stores = stores;
        this.server = server;
        this.fixture = fixture;
        this.reviews = reviews;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Mobile HTTPS handoff authenticates, verifies, imports and safely retries photographs", () => VerifyAsync().GetAwaiter().GetResult());
        tests.Run("Mobile reviews bound sparse points and isolate saved project artifacts", VerifyReview);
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
            hosting = server.RunAsync(directory.FullName, pairing => ready.SetResult(pairing), cancellation.Token);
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
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", pairing.Token);
            var remote = await client.GetFromJsonAsync<HandoffProject>("v1/project");
            Check(remote?.Id == store.Load().Id, "Pairing identifies the selected project");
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
            using var badExtension = await UploadAsync(client, bytes, hash, "../png");
            Check(badExtension.StatusCode == HttpStatusCode.BadRequest, "Filename traversal is rejected");
            store.Edit(project => project.Id = "replacement-project");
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

    private void VerifyReview()
    {
        var directory = Directory.CreateTempSubdirectory("echo-mobile-review-");
        try
        {
            var run = fixture.Create(directory.FullName);
            var projectId = run.Snapshot.Id;
            var review = reviews.Review(directory.FullName, projectId, run.Id);
            Check(review.Points.Count == 20000, "Sparse previews have a bounded point count");
            Check(review.Cameras.Count == 1 && review.Photos.Count == 2, "Camera poses and snapshot photographs survive");
            Check(review.Photos.Count(photo => !photo.Placed) == 1, "Unregistered photographs remain visible");
            Check(review.ModelBytes > 0 && review.ModelSha256?.Length == 64, "Download has a size and checksum");
            var model = reviews.Model(directory.FullName, projectId, run.Id);
            Check(Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(model))) == review.ModelSha256, "Checksum identifies the returned model");
            Check(reviews.Thumbnail(directory.FullName, projectId, run.Id, review.Photos[0].Id).Length > 0, "Source preview can be returned");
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

    private void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
