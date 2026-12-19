using Echo.Geometry;
using Echo.Models;
using Echo.Storage.Records;
using Echo.Storage.Resources;
using Echo.Storage;

namespace Echo.Simplification;

internal sealed class CollapseRegion
{
    public CollapseRegion(WorkBuffers? work, bool hasTolerances, bool inherited = false)
    {
        Work = work;
        Vertices = work?.List(new PositionRecordCodec()) ?? new List<V3>();
        Faces = work?.List(new FaceVerticesCodec()) ?? new List<FaceVertices>();
        OriginalVertices = work?.List(new IntRecordCodec()) ?? new List<int>();
        Locked = work?.List(new BoolRecordCodec()) ?? new List<bool>();
        OutputVertices = work?.List(new IntRecordCodec()) ?? new List<int>();
        OutputStates = work?.List(new VertexRecordCodec()) ?? new List<Vertex>();
        UnchangedFaces = work?.List(new BoolRecordCodec()) ?? new List<bool>();
        if (inherited)
        {
            InputUnchanged = work?.List(new BoolRecordCodec()) ?? new List<bool>();
        }

        if (hasTolerances)
        {
            Tolerances = work?.List(new DoubleRecordCodec()) ?? new List<double>();
            OutputTolerances = work?.List(new DoubleRecordCodec()) ?? new List<double>();
        }
    }

    public WorkBuffers? Work
    {
        get;
    }
    public IList<V3> Vertices
    {
        get;
    }
    public IList<FaceVertices> Faces
    {
        get;
    }
    public IList<int> OriginalVertices
    {
        get;
    }
    public IList<bool> Locked
    {
        get;
    }
    public IList<double>? Tolerances
    {
        get;
    }
    public IList<int> OutputVertices
    {
        get;
    }
    public IList<Vertex> OutputStates
    {
        get;
    }
    public IList<double>? OutputTolerances
    {
        get;
    }
    public Surface? Reduced
    {
        get; set;
    }
    public IList<bool>? InputUnchanged
    {
        get;
    }
    public IList<bool> UnchangedFaces
    {
        get;
    }
    public Surface Surface => new()
    {
        Vertices = new RecordListView<V3, double[]>(Vertices, point => point.Array),
        Faces = new RecordListView<FaceVertices, int[]>(Faces, face => [face.A, face.B, face.C])
    };

    public void PrepareRetry(CollapseRegionConstraint constraint, CancellationToken cancellation, SeamConflicts? seam = null)
    {
        // Protect the implicated part of the seam before widening to the whole band.
        // Keep the original input, never simplify a rejected result again.
        for (var index = 0; index < Faces.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var face = Faces[index];
            var triangle = new TriangleGeometry(Vertices[face.A], Vertices[face.B], Vertices[face.C]);
            if (seam is { IsLocal: true } ? seam.Touches(triangle) : constraint.MayTouchBoundary(triangle))
            {
                Locked[face.A] = true;
                Locked[face.B] = true;
                Locked[face.C] = true;
            }
        }

        ResetOutput();
    }

    // Retain the original quadrics so the finishing pass can simplify these
    // faces against their neighbours without recomputing other regions.
    public void RestoreOriginal(EdgeCollapse simplifier, CancellationToken cancellation)
    {
        ResetOutput();
        for (var index = 0; index < Vertices.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            OutputVertices.Add(index);
            OutputTolerances?.Add(Tolerances![index]);
        }

        for (var index = 0; index < Faces.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            UnchangedFaces.Add(true);
        }

        Reduced = simplifier.ReduceCore(Surface, Faces.Count, cancellation, work: Work,
            output: new CollapseOutput { Vertices = OutputVertices, States = OutputStates }, captureOnly: true);
    }

    private void ResetOutput()
    {
        OutputVertices.Clear();
        OutputStates.Clear();
        OutputTolerances?.Clear();
        UnchangedFaces.Clear();
        if (Reduced != null)
        {
            Release(Reduced.Vertices);
            Release(Reduced.Faces);
            Reduced = null;
        }
    }

    private void Release<T>(IList<T> records)
    {
        if (records is IDisposable disposable)
        {
            disposable.Dispose();
        }
        else if (records is List<T> list)
        {
            list.Clear();
            list.TrimExcess();
        }
    }
}
