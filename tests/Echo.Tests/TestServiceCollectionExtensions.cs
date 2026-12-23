using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Echo.Tests;

public static class TestServiceCollectionExtensions
{
    public static IServiceCollection AddTests(this IServiceCollection services, bool requireMetal)
    {
        services.AddSingleton<Echo.Host.IHostClient, TestHostClient>();
        services.AddSingleton<MobileReviewFixture>();
        services.AddSingleton<MobileAlignmentFixture>();
        services.AddSingleton<Echo.Mobile.MobileEngineComposition>();
        services.AddSingleton<ComputeBenchmarks>();
        services.AddSingleton<ReferenceDatasetTests>();
        services.AddSingleton<RunOptionsFixture>();

        Register<MeshMeasurementTests>((test, suite) => test.Run(suite));
        Register<ProjectCatalogTests>((test, suite) => test.Run(suite), "--project-catalog");
        Register<ArtifactInputFilterTests>((test, suite) => test.Run(suite), "--project-catalog");
        Register<CameraRegistrationTests>((test, suite) => test.Run(suite), "--alignment-performance");
        Register<ProcessingAllocationTests>((test, suite) => test.Run(suite), "--processing-allocations");
        Register<CloudResidencyTests>((test, suite) => test.Run(suite), "--cloud-overlap", "--processing-allocations");
        Register<CloudOverlapTests>((test, suite) => test.Run(suite), "--cloud-overlap");
        Register<EpipolarReductionTests>((test, suite) => test.Run(suite), "--alignment-performance");
        Register<RadialCalibrationTests>((test, suite) => test.Run(suite), "--alignment-performance", "--bundle-solver");
        Register<BundleLinearSolverTests>((test, suite) => test.Run(suite), "--alignment-performance", "--bundle-solver");
        Register<MobilePagingTests>((test, suite) => test.Run(suite), "--mobile");
        Register<MobileAlignmentTests>((test, suite) => test.Run(suite), "--mobile");
        Register<MobileCoverageTests>((test, suite) => test.Run(suite), "--coverage", "--mobile");
        Register<HandoffTests>((test, suite) => test.Run(suite), "--handoff");
        Register<CommandHelpTests>((test, suite) => test.Run(suite));
        Register<HumanOutputTests>((test, suite) => test.Run(suite));
        Register<ImageProjectionTests>((test, suite) => test.Run(suite), "--exchange");
        Register<RunScriptingTests>((test, suite) => test.Run(suite));
        Register<ColourGradingTests>((test, suite) => test.Run(suite));
        Register<ColourGradingPipelineTests>((test, suite) => test.Run(suite));
        Register<LodProcessingTests>((test, suite) => test.Run(suite), "--lod");
        Register<ReconstructionValidationTests>((test, suite) => test.Run(suite), "--validation");
        Register<SurfaceDepthSupportTests>((test, suite) => test.Run(suite), "--surface-depth-support", "--validation");
        Register<MatchingStorageTests>((test, suite) => test.Run(suite), "--matching-storage");
        Register<ExclusionRegionTests>((test, suite) => test.Run(suite), "--exclusions");
        Register<CropPipelineTests>((test, suite) => test.Run(suite), "--exclusions");
        Register<ModelAssetCacheTests>((test, suite) => test.Run(suite), "--model-cache");
        Register<SemanticArtifactReuseTests>((test, suite) => test.Run(suite), "--model-cache");
        Register<FusionCandidateTests>((test, suite) => test.Run(suite), "--fusion");
        Register<FusionIntegrationTests>((test, suite) => test.Run(suite), "--fusion");
        Register<ProcessingTelemetryTests>((test, suite) => test.Run(suite), "--telemetry");
        Register<PerformanceTraceTests>((test, suite) => test.Run(suite), "--telemetry");
        Register<PerformanceDiagnosticsTests>((test, suite) => test.Run(suite), "--telemetry");
        Register<PerformanceTraceExportTests>((test, suite) => test.Run(suite), "--telemetry");
        Register<ProgressivePreviewTests>((test, suite) => test.Run(suite), "--alignment-performance", "--telemetry");
        Register<SceneStorageTests>((test, suite) => test.Run(suite), "--scene-storage");
        Register<MeshingOptimizationTests>((test, suite) => test.Run(suite), "--mesh");
        Register<BoundaryTrimTests>((test, suite) => test.Run(suite), "--mesh", "--boundary-trim");
        Register<MeshCollisionTests>((test, suite) => test.Run(suite), "--mesh", "--mesh-collisions");
        Register<DiskIoTests>((test, suite) => test.Run(suite), "--disk-io");
        Register<GisExportTests>((test, suite) => test.Run(suite), "--gis");
        Register<GeographicFormatTests>((test, suite) => test.Run(suite), "--gis");
        Register<RunExchangeTests>((test, suite) => test.Run(suite), "--exchange", "--gis");
        Register<RunExchangeTests>((test, suite) => test.RunMetadataTests(suite), "--glb-metadata", "--exchange");
        Register<RunExchangeTests>((test, suite) => test.RunHandoffTests(suite), "--gis");
        Register<GisCommandTests>((test, suite) => test.Run(suite), "--gis");
        Register<RenderCommandTests>((test, suite) => test.Run(suite), "--render");
        Register<StagePreviewTests>((test, suite) => test.Run(suite), "--render");
        Register<PagingTests>((test, suite) => test.Run(suite), "--mesh", "--paging");
        Register<PagingSerializationTests>((test, suite) => test.Run(suite), "--paging");
        Register<MetadataTests>((test, suite) => test.Run(suite));
        Register<HeifImportTests>((test, suite) => test.Run(suite), "--handoff");
        Register<JsonDecodingTests>((test, suite) => test.Run(suite));
        Register<TextureRunOptionsTests>((test, suite) => test.Run(suite), "--texture");
        Register<MobilePhotoSubsetTests>((test, suite) => test.Run(suite), "--photo-trimming", "--mobile");
        Register<PhotoDeduplicationTests>((test, suite) => test.Run(suite), "--photo-trimming");
        Register<ScaleSpaceFeatureTests>((test, suite) => test.Run(suite));
        Register<GuidedMatchingTests>((test, suite) => test.Run(suite));
        Register<AlignmentVerificationTests>((test, suite) => test.Run(suite), "--alignment-verification");
        Register<FundamentalMatrixEstimatorTests>((test, suite) => test.Run(suite), "--alignment-verification");
        Register<Matrix3InverterTests>((test, suite) => test.Run(suite));
        Register<RunRecoveryTests>((test, suite) => test.Run(suite), "--mesh", "--run-recovery");
        Register<DepthProgressTests>((test, suite) => test.Run(suite));
        Register<DepthSkyFilterTests>((test, suite) => test.Run(suite), "--depth");
        Register<StereoImageFilterTests>((test, suite) => test.Run(suite), "--depth");
        Register<DepthBackendTests>((test, suite) => test.Run(suite), "--depth");
        Register<ProcessingMetadataTests>((test, suite) => test.Run(suite));
        Register<SemanticQualityTests>((test, suite) => test.Run(suite), "--depth");
        Register<VegetationCanopyTests>((test, suite) => test.Run(suite), "--mesh", "--depth");
        Register<DepthSupportTests>((test, suite) => test.Run(suite), "--depth");
        Register<DepthRecoveryTests>((test, suite) => test.Run(suite), "--depth");
        Register<DepthSamplingTests>((test, suite) => test.Run(suite), "--depth");
        Register<DepthRangeTests>((test, suite) => test.Run(suite));
        Register<DepthRangePreviewTests>((test, suite) => test.Run(suite));
        Register<ImageSetTests>((test, suite) => test.Run(suite), "--image-sets");
        Register<SubjectDistanceTests>((test, suite) => test.Run(suite), "--depth");
        Register<SubjectDistanceRunOptionsTests>((test, suite) => test.Run(suite));
        Register<DepthNeighbourTests>((test, suite) => test.Run(suite), "--depth");
        Register<StereoCostBatchTests>((test, suite) => test.Run(suite));
        Register<GrayscaleSamplerTests>((test, suite) => test.Run(suite));
        Register<ArtifactStorageTests>((test, suite) => test.Run(suite));
        Register<ProjectManagementTests>((test, suite) => test.Run(suite), "--project-files");
        Register<ProjectLayoutTests>((test, suite) => test.Run(suite), "--project-files");
        Register<ConfigurationResetTests>((test, suite) => test.Run(suite), "--project-files");
        Register<ProjectCloneTests>((test, suite) => test.Run(suite), "--project-files");
        Register<ProjectInspectionTests>((test, suite) => test.Run(suite));
        Register<GaussianBlurTests>((test, suite) => test.Run(suite));
        Register<FeatureSetCacheTests>((test, suite) => test.Run(suite), "--matching-storage");
        Register<ResourcePlannerTests>((test, suite) => test.Run(suite), "--compute", "--run-recovery");
        Register<OrderedWorkTests>((test, suite) => test.Run(suite));
        Register<ImageStageConcurrencyTests>((test, suite) => test.Run(suite), "--matching-storage");
        Register<MeshQualityTests>((test, suite) => test.Run(suite), "--mesh");
        Register<PhotographSelectionTests>((test, suite) => test.Run(suite), "--mesh", "--photographs");
        Register<MeshPhotographRefinerTests>((test, suite) => test.Run(suite), "--mesh", "--photograph-sharpness");
        Register<SurfaceCompletionTests>((test, suite) => test.Run(suite), "--mesh", "--surface-completion");
        Register<FinalHoleRepairTests>((test, suite) => test.Run(suite), "--mesh", "--surface-completion");
        Register<SurfaceIslandTests>((test, suite) => test.Run(suite));
        Register<SkyGuardTests>((test, suite) => test.Run(suite));
        Register<FusionQualityTests>((test, suite) => test.Run(suite), "--fusion");
        Register<FusionSettingsTests>((test, suite) => test.Run(suite), "--fusion");
        Register<TextureParameterizationTests>((test, suite) => test.Run(suite), "--texture", "--texture-charts");
        Register<TexturePackingTests>((test, suite) => test.Run(suite, requireMetal), "--texture");
        Register<TextureRestorationTests>((test, suite) => test.Run(suite), "--photo-restoration", "--processing-allocations", "--texture");
        Register<TexturePriorityTests>((test, suite) => test.Run(suite), "--texture");
        Register<TextureCompletionBudgetTests>((test, suite) => test.Run(suite), "--texture", "--texture-charts");
        Register<TextureChartDiagnosticTests>((test, suite) => test.Run(suite), "--texture", "--texture-charts");
        Register<TextureChartSeamTests>((test, suite) => test.Run(suite), "--texture", "--texture-charts");
        Register<RemeshTests>((test, suite) => test.Run(suite), "--remesh");
        Register<AdaptiveTextureTests>((test, suite) => test.Run(suite), "--texture", "--texture-charts", "--adaptive-texture");
        Register<TextureIslandReuseTests>((test, suite) => test.Run(suite), "--island-reuse", "--texture");
        Register<TexturePriorityPipelineTests>((test, suite) => test.Run(suite), "--photo-restoration", "--texture");
        Register<ComputeContractTests>((test, suite) => test.Run(suite), "--compute");
        Register<ComputeTests>((test, suite) => test.Run(suite, requireMetal), "--compute");
        Register<ComputePassTests>((test, suite) => test.Run(suite), "--compute");
        Register<ComputeTextureTests>((test, suite) => test.Run(suite), "--compute");
        Register<TerrainRasterSourceTests>((test, suite) => test.Run(suite), "--terrain-stitch");
        Register<TerrainStitchTests>((test, suite) => test.Run(suite), "--gis", "--terrain-stitch");
        Register<FusionIntegrationTests>((test, suite) => test.RunMetal(suite), "--compute", "--fusion");
        Register<ProcessingSettingsTests>((test, suite) => test.Run(suite), "--reconstruction");
        Register<TextureTests>((test, suite) => test.Run(suite), "--reconstruction", "--texture");
        Register<ProcessingEfficiencyTests>((test, suite) => test.Run(suite), "--reconstruction");
        Register<LineFeatureTests>((test, suite) => test.Run(suite), "--reconstruction");
        Register<ResetCommandTests>((test, suite) => test.Run(suite), "--reconstruction");
        Register<FeatureExtractionTests>((test, suite) => test.Run(suite), "--reconstruction");
        Register<CloudProcessingTests>((test, suite) => test.Run(suite), "--reconstruction", "--cloud-overlap");
        Register<VisualReconstructionTests>((test, suite) => test.Run(suite), "--reconstruction");
        Register<ReconstructionTests>((test, suite) => test.Run(suite), "--reconstruction");

        return services;

        void Register<T>(Action<T, TestSuite> run, params string[] groups) where T : class
        {
            services.TryAddSingleton<T>();
            services.AddSingleton(provider => new TestRegistration(
                suite => run(provider.GetRequiredService<T>(), suite), groups));
        }
    }
}
