# Echo.Matching

Matches and verifies correspondences between image pairs. It supports descriptor matching and geometry-guided matching for an existing camera solution.

## Main classes

- [FeatureMatcher.Match](FeatureMatcher.cs) — match point and line descriptors between two images.
- [DescriptorMatcher](DescriptorMatcher.cs) — select mutual nearest neighbours using squared-distance ratio and distance gates.
- [GuidedFeatureMatcher](GuidedFeatureMatcher.cs) — restrict correspondence searches using established camera geometry.
- [ImagePairVerifier](../Echo.Geometry/PairVerification/ImagePairVerifier.cs) — reject matches inconsistent with the estimated epipolar geometry.
