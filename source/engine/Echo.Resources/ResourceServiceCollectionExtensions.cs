using Microsoft.Extensions.DependencyInjection;

namespace Echo.Resources;

public static class ResourceServiceCollectionExtensions
{
    public static IServiceCollection AddResources(this IServiceCollection services)
    {
        services.AddSingleton<IProcessingResourcePlanner, ProcessingResourcePlanner>();
        return services;
    }
}
