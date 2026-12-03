# Echo.Simplification

Reduces mesh complexity using edge collapse. It retains more geometry in areas that need it and works with both resident and paged data.

## Main classes

- [EdgeCollapse.Reduce](EdgeCollapse.cs) — reduce triangle count with quadric error metrics and topology/detail checks.
- [EdgeQuadric](EdgeQuadric.cs) — accumulate plane-error terms and score candidate positions.
- [CollapseCandidateQueue](CollapseCandidateQueue.cs) — prioritize collapses and discard stale candidates.
- [EdgeCollapse.ReduceWithLockedVertices / ReduceTextured](EdgeCollapse.cs) — preserve required boundaries or carry UVs through simplification.
