# Echo.SceneSemantics

Classifies scene content with local ONNX models. It manages model assets and exposes the segmentation results used by reconstruction stages.

## Main classes

- [SemanticModelProvider](SemanticModelProvider.cs) — locate or acquire the configured model through the asset cache.
- [SceneSegmenter.Open](SceneSegmenter.cs) — choose an ONNX CPU/CoreML inference session.
- [SkySegmentationSession.Segment](SkySegmentationSession.cs) — predict sky once per image and refine the mask with photograph colours and camera elevation.
- [SceneSegmentationSession.Segment](SceneSegmentationSession.cs) — prepare the image and evaluate class logits.
- [SemanticProbabilities.Decode](SemanticProbabilities.cs) — normalize logits and aggregate sky, rock and vegetation probabilities.
