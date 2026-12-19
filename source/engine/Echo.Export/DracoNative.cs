using System.Runtime.InteropServices;

namespace Echo.Export;

internal static partial class DracoNative
{
    [LibraryImport("echo-draco", EntryPoint = "echo_draco_surface")]
    internal static unsafe partial int Surface(byte* bytes, int length, int positionId, int uvId, int vertices, int faces,
        float* positions, float* uvs, uint* indices);

    [LibraryImport("echo-draco", EntryPoint = "echo_draco_encode_v2")]
    internal static unsafe partial int Encode(float* positions, float* normals, float* uvs, uint* indices,
        int vertices, int triangles, int uvBits, int positionBits, out DracoMeshInfo result);

    [LibraryImport("echo-draco", EntryPoint = "echo_draco_free")]
    internal static partial void Free(nint data);
}
