using Microsoft.Extensions.DependencyInjection;

namespace Echo.Handoff;

public static class HandoffServiceCollectionExtensions
{
    public static IServiceCollection AddHandoff<TProcessing>(this IServiceCollection services) where TProcessing : class, IHandoffProcessing
    {
        services.AddSingleton<IHandoffImporter, HandoffImporter>();
        services.AddSingleton<IHandoffPhotos, HandoffPhotos>();
        services.AddSingleton<IHandoffTrackStore, HandoffTrackStore>();
        services.AddSingleton<IHandoffTerrain, HandoffTerrain>();
        services.AddSingleton<IHandoffOutputs, HandoffOutputs>();
        services.AddSingleton<IHandoffVertexReader, HandoffVertexReader>();
        services.AddSingleton<IReconstructionReviewBuilder, ReconstructionReviewBuilder>();
        services.AddSingleton<IHandoffReviews, HandoffReviews>();
        services.AddSingleton<IHandoffProcessing, TProcessing>();
        services.AddSingleton<IHandoffServer, HandoffServer>();
        return services;
    }
}
