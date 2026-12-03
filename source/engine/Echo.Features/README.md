# Echo.Features

Detects and describes image features used by matching. It also integrates line junctions and applies feature limits.

## Main classes

- [FeatureExtractor.Extract](FeatureExtractor.cs) — load grayscale imagery, select SIFT-style or Harris point candidates plus lines/junctions and enforce feature limits.
- [ScaleSpaceFeatures.Detect](ScaleSpaceFeatures.cs) — build Gaussian octaves and difference-of-Gaussian images for SIFT-style features.
- [ScaleSpaceExtrema.Find](ScaleSpaceExtrema.cs) — localize extrema and reject weak or edge-like responses.
- [GradientDescriptor](GradientDescriptor.cs) — assign orientations and build normalized gradient histograms.
- [GaussianBlur.Apply](GaussianBlur.cs) — apply separable Gaussian filtering on CPU or Metal.
