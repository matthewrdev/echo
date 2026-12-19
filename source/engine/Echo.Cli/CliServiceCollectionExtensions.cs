using Echo.Host;
using Echo.Cli.Commands.Configuration;
using Echo.Cli.Commands.Export;
using Echo.Cli.Commands.Geography;
using Echo.Cli.Commands.Hints;
using Echo.Cli.Commands.Images;
using Echo.Cli.Commands.Measurements;
using Echo.Cli.Commands.ImageProjection;
using Echo.Cli.Commands.Processing;
using Echo.Cli.Commands.Previews;
using Echo.Cli.Commands.Projects;
using Echo.Cli.Commands.Runtime;
using Echo.Cli.Commands.Storage;
using Echo.Cli.Commands.Tracing;
using Microsoft.Extensions.DependencyInjection;

namespace Echo.Cli;

public static class CliServiceCollectionExtensions
{
    public static IServiceCollection AddCli(this IServiceCollection services)
    {
        Echo.Handoff.HandoffServiceCollectionExtensions.AddHandoff(services);
        services.AddSingleton<IHostStore, HostStore>();
        services.AddSingleton<IHostProcess, HostProcess>();
        services.AddSingleton<IHostServer, HostServer>();
        services.AddSingleton<IHostClient, HostClient>();
        services.AddSingleton<ICliCommand, HostCommand>();
        services.AddSingleton<ICliCommand, MonitorCommand>();
        services.AddSingleton<ICliCommand, SurveyCommand>();
        services.AddSingleton<ICliCommand, FieldCommand>();
        services.AddSingleton<ICliCommand, PreflightCommand>();
        services.AddSingleton<IArgumentParser, ArgumentParser>();
        services.AddSingleton<ICommandApplication, CommandApplication>();
        services.AddSingleton<ICommandOutput, CommandOutput>();
        services.AddSingleton<IHumanCommandOutput, HumanCommandOutput>();
        services.AddSingleton<ICliCommand, ArtifactPreviewCommand>();
        services.AddSingleton<ICliCommand, ConfigurationCommand>();
        services.AddSingleton<ICliCommand, DoctorCommand>();
        services.AddSingleton<ICliCommand, DepthRangeCommand>();
        services.AddSingleton<ICliCommand, DroneScanCommand>();
        services.AddSingleton<ICliCommand, ExchangeCommand>();
        services.AddSingleton<ICliCommand, GisCommand>();
        services.AddSingleton<ICliCommand, GeographicProbeCommand>();
        services.AddSingleton<IGeographicRunModelSource, GeographicRunModelSource>();
        services.AddSingleton<ICliCommand, GlbCommand>();
        services.AddSingleton<ICliCommand, RemeshCommand>();
        services.AddSingleton<ICliCommand, DefaultCameraCommand>();
        services.AddSingleton<ICliCommand, GpsPolygonsCommand>();
        services.AddSingleton<IHintFactory, HintFactory>();
        services.AddSingleton<ICliCommand, HintsCommand>();
        services.AddSingleton<ICliCommand, ImagesCommand>();
        services.AddSingleton<ICliCommand, MeasureCommand>();
        services.AddSingleton<ICliCommand, MobileCommand>();
        services.AddSingleton<ICliCommand, InspectCommand>();
        services.AddSingleton<ICliCommand, QualityReportCommand>();
        services.AddSingleton<ICliCommand, MappingCommand>();
        services.AddSingleton<ICliCommand, MappingMosaicCommand>();
        services.AddSingleton<ICliCommand, PipelineCommand>();
        services.AddSingleton<ICliCommand, PreviewCommand>();
        services.AddSingleton<ICliCommand, ProjectCommand>();
        services.AddSingleton<ICliCommand, ProjectCatalogCommand>();
        services.AddSingleton<ICliCommand, PointPhotosCommand>();
        services.AddSingleton<ICliCommand, ProjectImageGeometryCommand>();
        services.AddSingleton<ICliCommand, RenderCommand>();
        services.AddSingleton<ICliCommand, RunCommand>();
        services.AddSingleton<ICliCommand, RuntimeInfoCommand>();
        services.AddSingleton<IRuntimeInfoProvider, RuntimeInfoProvider>();
        services.AddSingleton<ICliCommand, SetsCommand>();
        services.AddSingleton<ICliCommand, StorageCommand>();
        services.AddSingleton<ICliCommand, StitchTerrainCommand>();
        services.AddSingleton<ICliCommand, TraceCommand>();

        return services;
    }
}
