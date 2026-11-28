using Microsoft.Extensions.DependencyInjection;

namespace Echo.Handoff;

public static class HandoffServiceCollectionExtensions
{
    public static IServiceCollection AddHandoff(this IServiceCollection services)
    {
        services.AddSingleton<IHandoffImporter, HandoffImporter>();
        services.AddSingleton<IHandoffReviews, HandoffReviews>();
        services.AddSingleton<IHandoffServer, HandoffServer>();
        return services;
    }
}
