using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Echo.Optimization.Accelerate;

public static class AccelerateOptimizationServiceCollectionExtensions
{
    public static IServiceCollection AddAccelerateOptimization(this IServiceCollection services)
    {
        services.AddOptimization();
        services.Replace(ServiceDescriptor.Singleton<IBundleLinearSolver, AccelerateBundleLinearSolver>());

        return services;
    }
}
