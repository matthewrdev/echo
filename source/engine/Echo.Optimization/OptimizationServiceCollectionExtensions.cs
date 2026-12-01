using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Echo.Optimization;

public static class OptimizationServiceCollectionExtensions
{
    public static IServiceCollection AddOptimization(this IServiceCollection services)
    {
        services.TryAddSingleton<ManagedBundleLinearSolver>();
        services.TryAddSingleton<IBundleLinearSolver, ManagedBundleLinearSolver>();
        services.TryAddSingleton<IBundleAdjuster, BundleAdjuster>();

        return services;
    }
}
