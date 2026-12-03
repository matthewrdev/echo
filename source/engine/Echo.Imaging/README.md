# Echo.Imaging

Loads, decodes and transforms raster images. It uses macOS Image I/O for HEIF and handles the image orientation before downstream processing.

## Main classes

- [RasterImageService.Decode](RasterImageService.cs) — decode source pixels and apply supported orientation handling.
- [RasterImageService.ResizeGray](RasterImageService.cs) — resize and convert images for feature and depth processing.
- [GrayscaleSampler.Sample](GrayscaleSampler.cs) — bilinearly sample pixels, returning NaN outside the valid interpolation region.
- [ColourGradeTransform.Apply](ColourGradeTransform.cs) — apply exposure, tone and colour adjustments.
