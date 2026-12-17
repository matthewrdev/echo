import Metal

final class MetalDepthBatch {
    var jobs: MTLBuffer?
    // Global planes use the session-wide buffer. Their compact output
    // can therefore reuse the slot used for local hypothesis uploads.
    var localOrSummary: MTLBuffer?
    var costs: MTLBuffer?
    var fallback: MTLBuffer?
}
