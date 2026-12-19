using System.Numerics;

namespace Echo.Export;

internal readonly record struct GlbInstance(int Mesh, Matrix4x4 Transform);
