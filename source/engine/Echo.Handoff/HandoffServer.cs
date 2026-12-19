using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading.Channels;
using Echo.Models;
using Echo.Projects;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Logging;

namespace Echo.Handoff;

public sealed class HandoffServer : IHandoffServer
{
    private readonly IProjectStoreFactory stores;
    private readonly IHandoffImporter importer;
    private readonly IHandoffReviews reviews;
    private readonly IHandoffProcessing processing;
    private readonly IHandoffPhotos photos;
    private readonly IHandoffOutputs outputs;
    private readonly IHandoffTerrain terrain;

    public HandoffServer(IProjectStoreFactory stores, IHandoffImporter importer, IHandoffReviews reviews,
        IHandoffProcessing processing, IHandoffPhotos photos, IHandoffOutputs outputs, IHandoffTerrain terrain)
    {
        this.stores = stores;
        this.importer = importer;
        this.reviews = reviews;
        this.processing = processing;
        this.photos = photos;
        this.outputs = outputs;
        this.terrain = terrain;
    }

    public async Task RunAsync(string project, Action<HandoffPairing> ready, CancellationToken cancellation,
        Action<HandoffProgress>? progress = null)
    {
        var session = progress == null ? null : new HandoffSessionProgress(progress);
        var data = stores.Open(project).Load();
        var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        using var key = RSA.Create(2048);
        var certificateRequest = new CertificateRequest("CN=Echo Mobile Handoff", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = certificateRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1));
        const int maximumTransfers = 4;
        using var transferGate = new SemaphoreSlim(maximumTransfers);
        var uploads = Channel.CreateBounded<HandoffUpload>(maximumTransfers);
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(server =>
        {
            server.Limits.MaxRequestBodySize = HandoffImporter.MaximumPhotoBytes;
            server.Limits.MaxConcurrentConnections = 8;
            server.ListenAnyIP(0, listener =>
            {
                // Let URLSession reuse independent connections for large simultaneous uploads.
                listener.Protocols = HttpProtocols.Http1;
                listener.UseHttps(certificate);
            });
        });
        await using var app = builder.Build();
        app.Use(async (context, next) =>
        {
            var supplied = context.Request.Headers.Authorization.ToString();
            var expected = "Bearer " + token;
            var authenticated = supplied.Length == expected.Length
                && CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(supplied), System.Text.Encoding.UTF8.GetBytes(expected));
            if (!authenticated)
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }

            context.Response.Headers.CacheControl = "no-store";
            var activity = Activity(context.Request);
            session?.Begin(activity);
            var completed = false;
            try
            {
                await next(context);
                completed = context.Response.StatusCode is >= 200 and < 300;
            }
            catch (EchoException error) when (!context.Response.HasStarted)
            {
                context.Response.StatusCode = error.ExitCode == 6 ? 409 : 400;
                await context.Response.WriteAsJsonAsync(error.Message);
            }
            catch (Exception error) when ((error is IOException or UnauthorizedAccessException) && !context.Response.HasStarted)
            {
                context.Response.StatusCode = 409;
                await context.Response.WriteAsJsonAsync("The saved result is unavailable or the project is busy. Retry when processing finishes.");
            }
            finally
            {
                session?.End(activity, !completed);
            }
        });
        app.MapGet("/v1/project", () =>
        {
            var current = stores.Open(project).Load();
            if (current.Id != data.Id)
            {
                throw new EchoException("The desktop project changed. Pair again.", 6);
            }

            return Results.Json(new HandoffProject { Id = current.Id, Name = current.Name });
        });
        app.MapGet("/v1/dem", (string sourceId, string area, CancellationToken aborted) =>
            Results.Json(terrain.Export(project, data.Id, sourceId, area, aborted)));
        app.MapGet("/v1/outputs", () => Results.Json(outputs.Read(project, data.Id)));
        app.MapPut("/v1/outputs", (HandoffOutputChanges changes) => Results.Json(outputs.Apply(project, data.Id, changes)));
        app.MapGet("/v1/processing", () => Results.Json(processing.Status(data.Id)));
        app.MapGet("/v1/processing/preview", (string jobId, CancellationToken aborted) =>
        {
            var status = processing.Status(data.Id);
            var active = status.ProjectId == data.Id && status.JobId == jobId && status.State == "running";
            if (!active || status.RunId == null)
            {
                throw new EchoException("No preview for this processing request.", 6);
            }

            return Results.Json(reviews.Preview(project, data.Id, status.RunId, aborted));
        });
        app.MapPost("/v1/processing", (string jobId) => Results.Json(processing.Start(project, data.Id, jobId, cancellation)));
        app.MapDelete("/v1/processing", (string jobId) => Results.Json(processing.Cancel(data.Id, jobId)));
        app.MapGet("/v1/photos/{imageId}/thumbnail", (string imageId) => Results.File(
            photos.Thumbnail(project, data.Id, imageId), "image/jpeg"));
        app.MapGet("/v1/photos", () => Results.Json(photos.Catalog(project, data.Id)));
        app.MapGet("/v1/photos/{imageId}/original", (string imageId) => Results.File(
            photos.Original(project, data.Id, imageId), "application/octet-stream"));
        app.MapGet("/v1/runs", () => Results.Json(reviews.Runs(project, data.Id)));
        app.MapGet("/v1/runs/{runId}/review", (string runId) => Results.Json(reviews.Review(project, data.Id, runId)));
        app.MapGet("/v1/runs/{runId}/model", (string runId) => Results.File(
            reviews.Model(project, data.Id, runId), "model/gltf-binary"));
        app.MapGet("/v1/runs/{runId}/photos/{imageId}", (string runId, string imageId) => Results.File(
            reviews.Thumbnail(project, data.Id, runId, imageId), "image/jpeg"));
        app.MapGet("/v1/photos/received", (string set) => Results.Json(importer.Received(project, data.Id, set)));
        app.MapPost("/v1/photos", async (HttpContext context) =>
        {
            using var transfer = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, cancellation);
            await transferGate.WaitAsync(transfer.Token);
            try
            {
                var receipt = await importer.ReceiveAsync(uploads.Writer, context.Request.Body, context.Request.ContentLength ?? -1,
                    context.Request.Headers["X-Echo-Sha256"].ToString(),
                    context.Request.Headers["X-Echo-Extension"].ToString(),
                    context.Request.Query["set"].ToString(), transfer.Token, session == null ? null : session.Receive);
                session?.Confirm(receipt.Sha256);
                return Results.Json(receipt);
            }
            catch (EchoException error)
            {
                return Results.Json(error.Message, statusCode: error.ExitCode == 6 ? 409 : 400);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                return Results.Json("Could not import this photo. Check that it is readable and the Mac has free disk space.", statusCode: 400);
            }
            finally
            {
                transferGate.Release();
            }
        });
        await app.StartAsync(cancellation);
        var importing = importer.ImportAsync(project, data.Id, uploads.Reader);
        try
        {
            var port = new Uri(app.Urls.Single()).Port;
            ready(new HandoffPairing
            {
                ProjectId = data.Id,
                ProjectName = data.Name,
                Token = token,
                CertificateSha256 = Convert.ToHexStringLower(SHA256.HashData(certificate.RawData)),
                Addresses = Addresses(port)
            });
            await Task.Delay(Timeout.Infinite, cancellation);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        finally
        {
            try
            {
                await processing.StopAsync();
                await app.StopAsync(CancellationToken.None);
            }
            finally
            {
                uploads.Writer.TryComplete();
                await importing;
            }
        }
    }

    private string Activity(HttpRequest request)
    {
        if (request.Path == "/v1/photos" && HttpMethods.IsPost(request.Method))
        {
            return "upload";
        }

        if (request.Path == "/v1/outputs")
        {
            return HttpMethods.IsPut(request.Method) ? "save" : "settings";
        }

        if (request.Path.Value?.EndsWith("/original", StringComparison.OrdinalIgnoreCase) == true)
        {
            return "download";
        }

        return request.Path.StartsWithSegments("/v1/photos") ? "catalog" : "project";
    }

    private string[] Addresses(int port)
    {
        var addresses = NetworkInterface.GetAllNetworkInterfaces()
            .Where(network => network.OperationalStatus == OperationalStatus.Up && network.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .OrderBy(network => network.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? 0 : 1)
            .SelectMany(network => network.GetIPProperties().UnicastAddresses)
            .Select(item => item.Address)
            .Where(address => Socket.OSSupportsIPv6 || address.AddressFamily == AddressFamily.InterNetwork);
        return HandoffAddresses.Format(addresses, port);
    }
}
