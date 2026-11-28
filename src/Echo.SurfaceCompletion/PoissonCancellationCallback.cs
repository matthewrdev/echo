using System.Runtime.InteropServices;

namespace Echo.SurfaceCompletion;

[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
internal delegate int PoissonCancellationCallback();
