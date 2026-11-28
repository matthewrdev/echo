using System.Runtime.InteropServices;
using System.Text;

namespace Echo.SurfaceCompletion;

internal static class PoissonNative
{
    [DllImport("EchoPoisson", EntryPoint = "echo_poisson_reconstruct", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int Reconstruct(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string input,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string output,
        int depth, StringBuilder error, int capacity,
        PoissonCancellationCallback cancelled, PoissonProgressCallback progress);
}
