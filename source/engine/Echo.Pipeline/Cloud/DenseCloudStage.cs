using System.Text;
using Echo.Storage.Artifacts;
using Echo.Compute;
using Echo.DenseCloud;
using Echo.Infrastructure;
using Echo.Models;
using Echo.Pipeline.Runs;
using Echo.Storage.Records;
using Echo.Storage;

namespace Echo.Pipeline.Cloud;

/// <summary>Builds and publishes a dense cloud from depth samples supported across views.</summary>
public sealed class DenseCloudStage : IPipelineStage
{
    private readonly IFileOperations fileOperations;
    private readonly ICloudBuilder cloudBuilder;
    private readonly ICloudStore cloudStore;

    public DenseCloudStage(IFileOperations fileOperations, ICloudBuilder cloudBuilder, ICloudStore cloudStore)
    {
        this.fileOperations = fileOperations;
        this.cloudBuilder = cloudBuilder;
        this.cloudStore = cloudStore;
    }

    public string Name => "cloud";
    public int Order => 4;

    public void Execute(RunContext context)
    {
        var alignment = context.Artifact("alignment");
        var depthUnits = context.DepthUnits();
        var settings = context.Run.Snapshot.Settings;
        var implementation = context.ComputeImplementation(ComputeOperation.Cloud);
        var inputs = new DenseCloudInputs(depthUnits, alignment, settings, implementation);
        var previews = context.Headless ? null : new RunPreviewPublisher(context, fileOperations, RunPreviewStage.Cloud);
        var cloudPath = context.Build(Name, inputs, directory =>
        {
            var maps = context.DepthMaps(depthUnits, index =>
                context.ReportProgress(Name, $"Loading depth map {index + 1:N0} of {depthUnits.Count:N0}…", index, depthUnits.Count));
            var names = context.Run.Snapshot.Images.ToDictionary(image => image.Id, image => image.Name);
            var cloud = cloudBuilder.Build(
                context.Store, context.ProcessingProject, context.Scene(), maps, context.Cancellation,
                progress => context.ReportOperation(Name, new OperationProgress(
                    $"Dense cloud validation · {names[progress.ImageId]}",
                    $"Image {progress.ImageNumber:N0} of {progress.TotalImages:N0} · {progress.RetainedPoints:N0} points accepted",
                    progress.CompletedRows, progress.TotalRows, "rows")),
                previews == null ? null : previews.PublishCloud, context.Work?.List(new DenseRecordCodec()), () => previews?.IsDue == true);

            context.ReportProgress(Name, $"Saving {cloud.Samples.Count:N0} coloured points to the complete point cloud…");
            cloudStore.Write(Path.Combine(directory, "cloud.ply"), cloud);
            fileOperations.AtomicWrite(Path.Combine(directory, "cloud.bin"), stream =>
            {
                using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
                new DenseCloudReportCodec().Write(writer, CloudReportBuilder.Create(cloud));
            });
            context.ReportProgress(Name, $"Saved {cloud.Samples.Count:N0} points from {maps.Count:N0} images.", maps.Count, maps.Count);
        }, sources: [alignment, .. depthUnits]);
        context.Publish(Name, cloudPath);
    }
}
