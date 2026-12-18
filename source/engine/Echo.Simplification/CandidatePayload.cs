using Echo.Geometry;

namespace Echo.Simplification;

// The stable queue link already owns both endpoint IDs.
internal readonly record struct CandidatePayload(int RevisionA, int RevisionB, V3 Position, double Error)
{
    public CandidatePayload(in Candidate candidate)
        : this(candidate.RevisionA, candidate.RevisionB, candidate.Position, candidate.Error)
    {
    }
}
