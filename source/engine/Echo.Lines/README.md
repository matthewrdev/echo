# Echo.Lines

Detects line segments and junction features from grayscale images. Feature extraction and matching use these measurements as additional image evidence.

## Main classes

- [LineDetector.Detect](LineDetector.cs) — smooth gradients, grow aligned regions and fit/filter line segments.
- [LineDetector.Junctions](LineDetector.cs) — derive point features from compatible segment intersections.
