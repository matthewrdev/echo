using System.Runtime.InteropServices;

namespace Echo.Optimization.Accelerate;

internal static unsafe class AccelerateNative
{
    [DllImport("EchoAccelerate", EntryPoint = "echo_accelerate_factor")]
    internal static extern int Factor(int dimension, double* matrix);

    [DllImport("EchoAccelerate", EntryPoint = "echo_accelerate_solve")]
    internal static extern int Solve(int dimension, double* factor, double* solution);
}
