namespace Echo.Features;

// A Metal octave has already rejected most locations. Recompute the few
// differences touched by CPU refinement in the original single precision.
internal readonly record struct ScaleDifferencePlane(float[] Current, float[]? Previous)
{
    public float this[int index] => Previous == null ? Current[index] : Current[index] - Previous[index];
}
