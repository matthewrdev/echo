using Echo.Cli;
using Echo.Compute;
using Echo.Compute.Metal;
using Echo.DenseCloud;
using Echo.Depth;
using Echo.Depth.Metal;
using Echo.Export;
using Echo.Features;
using Echo.Fusion;
using Echo.Imaging;
using Echo.ImageProjection;
using Echo.Infrastructure;
using Echo.Lines;
using Echo.Matching;
using Echo.Meshing;
using Echo.Metadata;
using Echo.Migrate;
using Echo.Optimization;
using Echo.Optimization.Accelerate;
using Echo.Pipeline;
using Echo.Projects;
using Echo.Reconstruction;
using Echo.Rendering;
using Echo.SceneSemantics;
using Echo.Simplification;
using Echo.Storage;
using Echo.SurfaceCompletion;
using Echo.Telemetry;
using Echo.Tests;
using Echo.Texturing;
using Echo.Texturing.Metal;
using Echo.Validation;
using Microsoft.Extensions.DependencyInjection;

var services = new ServiceCollection();
Echo.Logging.LoggingServiceCollectionExtensions.AddLogging(services);
services
    .AddCompute()
    .AddMetalCompute()
    .AddDenseCloud()
    .AddDepth()
    .AddMetalDepth()
    .AddExport()
    .AddFeatures()
    .AddFusion()
    .AddImaging()
    .AddImageProjection()
    .AddInfrastructure()
    .AddLines()
    .AddMatching()
    .AddMeshing()
    .AddMetadata()
    .AddAccelerateOptimization()
    .AddPipeline()
    .AddProjects()
    .AddReconstruction()
    .AddSceneSemantics()
    .AddSimplification()
    .AddStorage()
    .AddSurfaceCompletion()
    .AddTelemetry()
    .AddTexturing()
    .AddMetalTexturing()
    .AddRendering()
    .AddCli()
    .AddMigrate()
    .AddValidation()
    .AddTests();

using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });

if (args.Length == 2 && args[0] == "--mobile-alignment-fixture")
{
    provider.GetRequiredService<MobileAlignmentFixture>().Create(args[1]);
    return 0;
}

if (args.Length == 2 && args[0] == "--mobile-review-fixture")
{
    provider.GetRequiredService<MobileReviewFixture>().Create(args[1]);
    return 0;
}

var referenceAssetsIndex = Array.IndexOf(args, "--reference-assets");
if (args.Contains("--photo-trimming", StringComparer.Ordinal))
{
    var trimmingTests = new TestSuite();
    provider.GetRequiredService<PhotoDeduplicationTests>().Run(trimmingTests);
    return trimmingTests.Finish();
}

if (referenceAssetsIndex >= 0)
{
    var assetsRoot = referenceAssetsIndex + 1 < args.Length ? args[referenceAssetsIndex + 1] : Environment.GetEnvironmentVariable("ECHO_REFERENCE_ASSETS_ROOT");
    if (string.IsNullOrWhiteSpace(assetsRoot))
    {
        Console.Error.WriteLine("Pass --reference-assets PATH or set ECHO_REFERENCE_ASSETS_ROOT to the downloaded 3d-assets directory.");
        return 2;
    }

    var referenceTests = new TestSuite();
    provider.GetRequiredService<ReferenceDatasetTests>().Run(referenceTests, assetsRoot);
    return referenceTests.Finish();
}
if (args.Contains("--texture-charts", StringComparer.Ordinal))
{
    var chartTests = new TestSuite();
    provider.GetRequiredService<TextureChartDiagnosticTests>().Run(chartTests);
    provider.GetRequiredService<TextureChartSeamTests>().Run(chartTests);
    provider.GetRequiredService<TextureCompletionBudgetTests>().Run(chartTests);
    provider.GetRequiredService<TextureParameterizationTests>().Run(chartTests);
    return chartTests.Finish();
}

if (args.Contains("--cloud-overlap-benchmark", StringComparer.Ordinal))
{
    provider.GetRequiredService<CloudOverlapTests>().Benchmark();
    return 0;
}

if (args.Contains("--cloud-overlap", StringComparer.Ordinal))
{
    var cloudTests = new TestSuite();
    provider.GetRequiredService<CloudOverlapTests>().Run(cloudTests);
    provider.GetRequiredService<CloudResidencyTests>().Run(cloudTests);
    provider.GetRequiredService<CloudProcessingTests>().Run(cloudTests);
    return cloudTests.Finish();
}

if (args.Contains("--processing-allocations", StringComparer.Ordinal))
{
    var allocationTests = new TestSuite();
    provider.GetRequiredService<ProcessingAllocationTests>().Run(allocationTests);
    provider.GetRequiredService<CloudResidencyTests>().Run(allocationTests);
    provider.GetRequiredService<TextureRestorationTests>().Run(allocationTests);
    return allocationTests.Finish();
}

if (args.Contains("--alignment-performance", StringComparer.Ordinal))
{
    var alignmentTests = new TestSuite();
    provider.GetRequiredService<CameraRegistrationTests>().Run(alignmentTests);
    provider.GetRequiredService<EpipolarReductionTests>().Run(alignmentTests);
    provider.GetRequiredService<BundleLinearSolverTests>().Run(alignmentTests);
    provider.GetRequiredService<ProgressivePreviewTests>().Run(alignmentTests);
    return alignmentTests.Finish();
}

if (args.Contains("--alignment-verification", StringComparer.Ordinal))
{
    var verificationTests = new TestSuite();
    provider.GetRequiredService<AlignmentVerificationTests>().Run(verificationTests);
    provider.GetRequiredService<FundamentalMatrixEstimatorTests>().Run(verificationTests);
    return verificationTests.Finish();
}

if (args.Contains("--photographs", StringComparer.Ordinal))
{
    var photographTests = new TestSuite();
    provider.GetRequiredService<PhotographSelectionTests>().Run(photographTests);
    return photographTests.Finish();
}

if (args.Contains("--photograph-sharpness", StringComparer.Ordinal))
{
    var sharpnessTests = new TestSuite();
    provider.GetRequiredService<MeshPhotographRefinerTests>().Run(sharpnessTests);
    return sharpnessTests.Finish();
}

if (args.Contains("--surface-completion", StringComparer.Ordinal))
{
    var completionTests = new TestSuite();
    provider.GetRequiredService<SurfaceCompletionTests>().Run(completionTests);
    provider.GetRequiredService<FinalHoleRepairTests>().Run(completionTests);
    return completionTests.Finish();
}

if (args.Contains("--surface-depth-support", StringComparer.Ordinal))
{
    var supportTests = new TestSuite();
    provider.GetRequiredService<SurfaceDepthSupportTests>().Run(supportTests);
    return supportTests.Finish();
}

if (args.Contains("--exchange", StringComparer.Ordinal))
{
    var exchangeTests = new TestSuite();
    provider.GetRequiredService<RunExchangeTests>().Run(exchangeTests);
    return exchangeTests.Finish();
}

if (args.Contains("--reconstruction", StringComparer.Ordinal))
{
    return provider.GetRequiredService<ReconstructionTests>().Run();
}
var scaleTests = new TestSuite();
provider.GetRequiredService<MeshMeasurementTests>().Run(scaleTests);
provider.GetRequiredService<ProjectCatalogTests>().Run(scaleTests);
if (args.Contains("--project-catalog", StringComparer.Ordinal))
{
    return scaleTests.Finish();
}

provider.GetRequiredService<CameraRegistrationTests>().Run(scaleTests);
provider.GetRequiredService<ProcessingAllocationTests>().Run(scaleTests);
provider.GetRequiredService<CloudResidencyTests>().Run(scaleTests);
provider.GetRequiredService<CloudOverlapTests>().Run(scaleTests);
provider.GetRequiredService<EpipolarReductionTests>().Run(scaleTests);
provider.GetRequiredService<BundleLinearSolverTests>().Run(scaleTests);
if (args.Contains("--bundle-solver", StringComparer.Ordinal))
{
    return scaleTests.Finish();
}

if (args.Contains("--island-reuse", StringComparer.Ordinal))
{
    provider.GetRequiredService<TextureIslandReuseTests>().Run(scaleTests);
    return scaleTests.Finish();
}
if (args.Contains("--lod-parallel-benchmark", StringComparer.Ordinal))
{
    provider.GetRequiredService<LodProcessingTests>().BenchmarkParallel(args.Contains("--terrain", StringComparer.Ordinal));
    return 0;
}
if (args.Contains("--lod-benchmark", StringComparer.Ordinal))
{
    provider.GetRequiredService<LodProcessingTests>().Benchmark();
    return 0;
}

if (args.Contains("--lod", StringComparer.Ordinal))
{
    provider.GetRequiredService<LodProcessingTests>().Run(scaleTests);
    return scaleTests.Finish();
}

if (args.Contains("--photo-restoration", StringComparer.Ordinal))
{
    provider.GetRequiredService<TextureRestorationTests>().Run(scaleTests);
    provider.GetRequiredService<TexturePriorityPipelineTests>().Run(scaleTests);
    return scaleTests.Finish();
}

provider.GetRequiredService<MobileAlignmentTests>().Run(scaleTests);
if (args.Contains("--mobile", StringComparer.Ordinal))
{
    return scaleTests.Finish();
}

provider.GetRequiredService<HandoffTests>().Run(scaleTests);
if (args.Contains("--handoff", StringComparer.Ordinal))
{
    return scaleTests.Finish();
}
provider.GetRequiredService<CommandHelpTests>().Run(scaleTests);
provider.GetRequiredService<HumanOutputTests>().Run(scaleTests);
provider.GetRequiredService<ImageProjectionTests>().Run(scaleTests);
provider.GetRequiredService<RunScriptingTests>().Run(scaleTests);
provider.GetRequiredService<ColourGradingTests>().Run(scaleTests);
provider.GetRequiredService<ColourGradingPipelineTests>().Run(scaleTests);
provider.GetRequiredService<LodProcessingTests>().Run(scaleTests);
provider.GetRequiredService<ReconstructionValidationTests>().Run(scaleTests);
provider.GetRequiredService<SurfaceDepthSupportTests>().Run(scaleTests);
if (args.Contains("--validation", StringComparer.Ordinal))
{
    return scaleTests.Finish();
}
if (args.Contains("--terrain-stitch", StringComparer.Ordinal))
{
    provider.GetRequiredService<TerrainRasterSourceTests>().Run(scaleTests);
    provider.GetRequiredService<TerrainStitchTests>().Run(scaleTests);
    return scaleTests.Finish();
}

if (args.Contains("--gis", StringComparer.Ordinal))
{
    provider.GetRequiredService<GisExportTests>().Run(scaleTests);
    provider.GetRequiredService<GisCommandTests>().Run(scaleTests);
    provider.GetRequiredService<TerrainStitchTests>().Run(scaleTests);
    provider.GetRequiredService<GeographicFormatTests>().Run(scaleTests);
    provider.GetRequiredService<RunExchangeTests>().Run(scaleTests);
    provider.GetRequiredService<RunExchangeTests>().RunHandoffTests(scaleTests);
    return scaleTests.Finish();
}
provider.GetRequiredService<MatchingStorageTests>().Run(scaleTests);
provider.GetRequiredService<MatchingMigrationTests>().Run(scaleTests);
if (args.Contains("--matching-storage", StringComparer.Ordinal))
{
    provider.GetRequiredService<FeatureSetCacheTests>().Run(scaleTests);
    provider.GetRequiredService<ImageStageConcurrencyTests>().Run(scaleTests);
    return scaleTests.Finish();
}
provider.GetRequiredService<ExclusionRegionTests>().Run(scaleTests);
provider.GetRequiredService<CropPipelineTests>().Run(scaleTests);
if (args.Contains("--exclusions", StringComparer.Ordinal))
{
    return scaleTests.Finish();
}
provider.GetRequiredService<ModelAssetCacheTests>().Run(scaleTests);
provider.GetRequiredService<SemanticArtifactReuseTests>().Run(scaleTests);
if (args.Contains("--model-cache", StringComparer.Ordinal))
{
    return scaleTests.Finish();
}
if (args.Contains("--compute", StringComparer.Ordinal))
{
    provider.GetRequiredService<ComputeContractTests>().Run(scaleTests);
    provider.GetRequiredService<ComputeTests>().Run(scaleTests, args.Contains("--require-metal", StringComparer.Ordinal));
    provider.GetRequiredService<ComputePassTests>().Run(scaleTests);
    provider.GetRequiredService<FusionIntegrationTests>().RunMetal(scaleTests);
    provider.GetRequiredService<ComputeTextureTests>().Run(scaleTests);
    if (args.Contains("--benchmark", StringComparer.Ordinal))
    {
        provider.GetRequiredService<ComputeBenchmarks>().Run();
    }

    return scaleTests.Finish();
}
if (args.Contains("--texture", StringComparer.Ordinal))
{
    provider.GetRequiredService<TextureRestorationTests>().Run(scaleTests);
    provider.GetRequiredService<TexturePriorityTests>().Run(scaleTests);
    provider.GetRequiredService<TextureCompletionBudgetTests>().Run(scaleTests);
    provider.GetRequiredService<TextureChartDiagnosticTests>().Run(scaleTests);
    provider.GetRequiredService<TextureChartSeamTests>().Run(scaleTests);
    provider.GetRequiredService<TextureIslandReuseTests>().Run(scaleTests);
    provider.GetRequiredService<TexturePriorityPipelineTests>().Run(scaleTests);
    provider.GetRequiredService<TexturePackingTests>().Run(scaleTests, args.Contains("--require-metal", StringComparer.Ordinal));
    provider.GetRequiredService<TextureParameterizationTests>().Run(scaleTests);
    provider.GetRequiredService<TextureTests>().Run(scaleTests);
    provider.GetRequiredService<TextureRunOptionsTests>().Run(scaleTests);
    return scaleTests.Finish();
}
provider.GetRequiredService<FusionCandidateTests>().Run(scaleTests);
provider.GetRequiredService<FusionIntegrationTests>().Run(scaleTests);
if (args.Contains("--fusion", StringComparer.Ordinal))
{
    provider.GetRequiredService<FusionQualityTests>().Run(scaleTests);
    provider.GetRequiredService<FusionSettingsTests>().Run(scaleTests);
    return scaleTests.Finish();
}
provider.GetRequiredService<ProcessingTelemetryTests>().Run(scaleTests);
provider.GetRequiredService<PerformanceTraceTests>().Run(scaleTests);
provider.GetRequiredService<PerformanceDiagnosticsTests>().Run(scaleTests);
provider.GetRequiredService<PerformanceTraceExportTests>().Run(scaleTests);
provider.GetRequiredService<ProgressivePreviewTests>().Run(scaleTests);
if (args.Contains("--telemetry", StringComparer.Ordinal))
{
    return scaleTests.Finish();
}
if (args.Contains("--depth", StringComparer.Ordinal))
{
    provider.GetRequiredService<DepthNeighbourTests>().Run(scaleTests);
    provider.GetRequiredService<SemanticQualityTests>().Run(scaleTests);
    provider.GetRequiredService<DepthSkyFilterTests>().Run(scaleTests);
    provider.GetRequiredService<StereoImageFilterTests>().Run(scaleTests);
    provider.GetRequiredService<DepthBackendTests>().Run(scaleTests);
    provider.GetRequiredService<DepthRecoveryTests>().Run(scaleTests);
    provider.GetRequiredService<DepthSamplingTests>().Run(scaleTests);
    return scaleTests.Finish();
}
if (args.Contains("--run-recovery", StringComparer.Ordinal))
{
    provider.GetRequiredService<RunRecoveryTests>().Run(scaleTests);
    return scaleTests.Finish();
}
if (args.Contains("--mesh", StringComparer.Ordinal))
{
    provider.GetRequiredService<MeshingOptimizationTests>().Run(scaleTests);
    provider.GetRequiredService<RunRecoveryTests>().Run(scaleTests);
    provider.GetRequiredService<MeshQualityTests>().Run(scaleTests);
    provider.GetRequiredService<PhotographSelectionTests>().Run(scaleTests);
    provider.GetRequiredService<MeshPhotographRefinerTests>().Run(scaleTests);
    provider.GetRequiredService<PagingTests>().Run(scaleTests);
    provider.GetRequiredService<SurfaceCompletionTests>().Run(scaleTests);
    provider.GetRequiredService<FinalHoleRepairTests>().Run(scaleTests);
    return scaleTests.Finish();
}
provider.GetRequiredService<SceneStorageTests>().Run(scaleTests);
if (args.Contains("--scene-storage", StringComparer.Ordinal))
{
    return scaleTests.Finish();
}
provider.GetRequiredService<MeshingOptimizationTests>().Run(scaleTests);
provider.GetRequiredService<DiskIoTests>().Run(scaleTests);
if (args.Contains("--disk-io", StringComparer.Ordinal))
{
    return scaleTests.Finish();
}
provider.GetRequiredService<GisExportTests>().Run(scaleTests);
provider.GetRequiredService<GeographicFormatTests>().Run(scaleTests);
provider.GetRequiredService<RunExchangeTests>().Run(scaleTests);
provider.GetRequiredService<RunExchangeTests>().RunHandoffTests(scaleTests);
provider.GetRequiredService<GisCommandTests>().Run(scaleTests);
provider.GetRequiredService<RenderCommandTests>().Run(scaleTests);
provider.GetRequiredService<StagePreviewTests>().Run(scaleTests);
provider.GetRequiredService<PagingTests>().Run(scaleTests);
provider.GetRequiredService<PagingSerializationTests>().Run(scaleTests);
if (args.Contains("--paging", StringComparer.Ordinal))
{
    return scaleTests.Finish();
}
provider.GetRequiredService<MetadataTests>().Run(scaleTests);
provider.GetRequiredService<HeifImportTests>().Run(scaleTests);
provider.GetRequiredService<JsonDecodingTests>().Run(scaleTests);
provider.GetRequiredService<TextureRunOptionsTests>().Run(scaleTests);
provider.GetRequiredService<PhotoDeduplicationTests>().Run(scaleTests);
provider.GetRequiredService<ScaleSpaceFeatureTests>().Run(scaleTests);
provider.GetRequiredService<GuidedMatchingTests>().Run(scaleTests);
provider.GetRequiredService<AlignmentVerificationTests>().Run(scaleTests);
provider.GetRequiredService<FundamentalMatrixEstimatorTests>().Run(scaleTests);
provider.GetRequiredService<Matrix3InverterTests>().Run(scaleTests);
provider.GetRequiredService<RunRecoveryTests>().Run(scaleTests);
provider.GetRequiredService<DepthProgressTests>().Run(scaleTests);
provider.GetRequiredService<DepthSkyFilterTests>().Run(scaleTests);
provider.GetRequiredService<StereoImageFilterTests>().Run(scaleTests);
provider.GetRequiredService<DepthBackendTests>().Run(scaleTests);
provider.GetRequiredService<ProcessingMetadataTests>().Run(scaleTests);
provider.GetRequiredService<SemanticQualityTests>().Run(scaleTests);
provider.GetRequiredService<DepthRecoveryTests>().Run(scaleTests);
provider.GetRequiredService<DepthSamplingTests>().Run(scaleTests);
provider.GetRequiredService<DepthRangeTests>().Run(scaleTests);
provider.GetRequiredService<SubjectDistanceTests>().Run(scaleTests);
provider.GetRequiredService<SubjectDistanceRunOptionsTests>().Run(scaleTests);
provider.GetRequiredService<DepthNeighbourTests>().Run(scaleTests);
provider.GetRequiredService<StereoCostBatchTests>().Run(scaleTests);
provider.GetRequiredService<GrayscaleSamplerTests>().Run(scaleTests);
provider.GetRequiredService<ArtifactStorageTests>().Run(scaleTests);
provider.GetRequiredService<ProjectManagementTests>().Run(scaleTests);
provider.GetRequiredService<ProjectCloneTests>().Run(scaleTests);
provider.GetRequiredService<ProjectInspectionTests>().Run(scaleTests);
provider.GetRequiredService<GaussianBlurTests>().Run(scaleTests);
provider.GetRequiredService<FeatureSetCacheTests>().Run(scaleTests);
provider.GetRequiredService<OrderedWorkTests>().Run(scaleTests);
provider.GetRequiredService<ImageStageConcurrencyTests>().Run(scaleTests);
provider.GetRequiredService<MeshQualityTests>().Run(scaleTests);
provider.GetRequiredService<PhotographSelectionTests>().Run(scaleTests);
provider.GetRequiredService<MeshPhotographRefinerTests>().Run(scaleTests);
provider.GetRequiredService<SurfaceCompletionTests>().Run(scaleTests);
provider.GetRequiredService<FinalHoleRepairTests>().Run(scaleTests);
provider.GetRequiredService<SurfaceIslandTests>().Run(scaleTests);
provider.GetRequiredService<SkyGuardTests>().Run(scaleTests);
provider.GetRequiredService<FusionQualityTests>().Run(scaleTests);
provider.GetRequiredService<FusionSettingsTests>().Run(scaleTests);
provider.GetRequiredService<TextureParameterizationTests>().Run(scaleTests);
provider.GetRequiredService<TexturePackingTests>().Run(scaleTests);
provider.GetRequiredService<TextureRestorationTests>().Run(scaleTests);
provider.GetRequiredService<TexturePriorityTests>().Run(scaleTests);
provider.GetRequiredService<TextureCompletionBudgetTests>().Run(scaleTests);
provider.GetRequiredService<TextureChartDiagnosticTests>().Run(scaleTests);
provider.GetRequiredService<TextureChartSeamTests>().Run(scaleTests);
provider.GetRequiredService<TextureIslandReuseTests>().Run(scaleTests);
provider.GetRequiredService<TexturePriorityPipelineTests>().Run(scaleTests);
provider.GetRequiredService<ComputeContractTests>().Run(scaleTests);
provider.GetRequiredService<ComputeTests>().Run(scaleTests, false);
provider.GetRequiredService<ComputePassTests>().Run(scaleTests);
provider.GetRequiredService<ComputeTextureTests>().Run(scaleTests);
return Math.Max(scaleTests.Finish(), provider.GetRequiredService<ReconstructionTests>().Run());
