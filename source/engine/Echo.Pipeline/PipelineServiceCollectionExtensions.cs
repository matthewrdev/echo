using Echo.Infrastructure;
using Echo.Matching;
using Echo.Pipeline.Filtering;
using Echo.Pipeline.Alignment;
using Echo.Pipeline.Artifacts;
using Echo.Pipeline.Cloud;
using Echo.Pipeline.DepthEstimation;
using Echo.Pipeline.Exporting;
using Echo.Pipeline.Features;
using Echo.Pipeline.Fusion;
using Echo.Pipeline.Matching;
using Echo.Pipeline.Previews;
using Echo.Pipeline.Meshes;
using Echo.Pipeline.Runs;
using Echo.Pipeline.Semantics;
using Echo.Pipeline.Texture;
using Echo.Pipeline.Tiles;
using Echo.Tiling;
using Microsoft.Extensions.DependencyInjection;

namespace Echo.Pipeline;

public static class PipelineServiceCollectionExtensions
{
    public static IServiceCollection AddPipeline(this IServiceCollection services)
    {
        services.AddSingleton<IArtifactInputFilter, ArtifactInputFilter>();
        services.AddSingleton<IDemGridReader, DemGridReader>();
        services.AddSingleton<IAlignmentPreviewReader, AlignmentPreviewReader>();
        services.AddSingleton<IAlignmentPreviewWriter, AlignmentPreviewWriter>();
        services.AddSingleton<IGuidedPairRecovery, GuidedPairRecovery>();
        services.AddSingleton<IArtifactStorageService, ArtifactStorageService>();
        services.AddSingleton<ICheckpointStore, CheckpointStore>();
        services.AddSingleton<ICheckpointPayloadCopier, CheckpointPayloadCopier>();
        services.AddSingleton<ICliffRecoveryArtifacts, CliffRecoveryArtifacts>();
        services.AddSingleton<IDepthRangePreviewService, DepthRangePreviewService>();
        services.AddSingleton<IFeatureSetCacheFactory, FeatureSetCacheFactory>();
        services.AddSingleton<IGisExportService, GisExportService>();
        services.AddSingleton<ITileExporter, TileExporter>();
        services.AddSingleton<ITileBuilder, TileBuilder>();
        services.AddSingleton<ITileBoundaryDetector, TileBoundaryDetector>();
        services.AddSingleton<ITileMeshProcessing, TileMeshProcessing>();
        services.AddSingleton<IMeshPhotographRefiner, MeshPhotographRefiner>();
        services.AddSingleton<MeshVegetationProcessing>();
        services.AddSingleton<MeshSurfaceCompletion>();
        services.AddSingleton<MeshArtifactWriter>();
        services.AddSingleton<IMeshSurfacePreparation, MeshSurfacePreparation>();
        services.AddSingleton<ITileTextureProcessing, TileTextureProcessing>();
        services.AddSingleton<ITilePackageWriter, TilePackageWriter>();
        services.AddSingleton<IImagePairSelector, ImagePairSelector>();
        services.AddSingleton<IImageWorkPlanner, ImageWorkPlanner>();
        services.AddSingleton<IOrderedWorkExecutor, OrderedWorkExecutor>();
        services.AddSingleton<IJsonReadMetadata, PipelineJsonReadMetadata>();
        services.AddSingleton<IPlyWriter, PlyWriter>();
        services.AddSingleton<IProcessor, Processor>();
        services.AddSingleton<IProjectInspector, ProjectInspector>();
        services.AddSingleton<IRunContextFactory, RunContextFactory>();
        services.AddSingleton<IRunExchangeService, RunExchangeService>();
        services.AddSingleton<IGlbRemesher, GlbRemesher>();
        services.AddSingleton<IModelLodExporter, ModelLodExporter>();
        services.AddSingleton<IRunStateRecovery, RunStateRecovery>();
        services.AddSingleton<ISceneSemanticArtifacts, SceneSemanticArtifacts>();
        services.AddSingleton<IStagePreviewArtifacts, StagePreviewArtifacts>();
        services.AddSingleton<IStageResetService, StageResetService>();
        services.AddSingleton<ITerrainStitchService, TerrainStitchService>();
        services.AddSingleton<HttpClient>(_ => new HttpClient { Timeout = TimeSpan.FromMinutes(5) });
        services.AddSingleton<ITerrainRasterSourceResolver, TerrainRasterSourceResolver>();
        services.AddSingleton<ITextureLayoutStore, TextureLayoutStore>();
        services.AddSingleton<ITextureSemanticSource, TextureSemanticSource>();
        services.AddSingleton<ICloudSemanticGridStore, CloudSemanticGridStore>();

        services.AddSingleton<IPipelineStage, FeatureStage>();
        services.AddSingleton<IPipelineStage, MatchingStage>();
        services.AddSingleton<ILensRectifier, LensRectifier>();
        services.AddSingleton<IPipelineStage, AlignmentStage>();
        services.AddSingleton<IPipelineStage, DepthStage>();
        services.AddSingleton<IPipelineStage, DenseCloudStage>();
        services.AddSingleton<IPipelineStage, FusionStage>();
        services.AddSingleton<IPipelineStage, MeshStage>();
        services.AddSingleton<IPipelineStage, TextureStage>();
        services.AddSingleton<IPipelineStage, ExportStage>();

        return services;
    }
}
