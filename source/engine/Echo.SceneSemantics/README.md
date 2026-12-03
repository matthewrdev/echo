# Echo.SceneSemantics

Classifies scene content with a local ONNX model. It manages model assets and exposes the segmentation results used by reconstruction stages.

## Main classes

- [SemanticModelProvider](SemanticModelProvider.cs) — locate or acquire the configured model through the asset cache.
- [SceneSegmenter.Open](SceneSegmenter.cs) — choose an ONNX CPU/CoreML inference session.
- [SceneSegmentationSession.Segment](SceneSegmentationSession.cs) — prepare the image and evaluate class logits.
- [SemanticProbabilities.Decode](SemanticProbabilities.cs) — normalize logits and aggregate sky, rock and vegetation probabilities.
