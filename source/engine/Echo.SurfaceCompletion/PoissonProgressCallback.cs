using System.Runtime.InteropServices;

namespace Echo.SurfaceCompletion;

[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
internal delegate void PoissonProgressCallback([MarshalAs(UnmanagedType.LPUTF8Str)] string message);
