import Foundation
import Metal

final class MetalDepthSession {
    let device: MTLDevice
    let queue: MTLCommandQueue
    let pipeline: MTLComputePipelineState
    let supported: MTLComputePipelineState?
    let summary: MTLComputePipelineState?
    let views: MTLBuffer
    let gray: MTLBuffer
    let viewCount: Int
    private let batches = [MetalDepthBatch(), MetalDepthBatch()]
    private let sharedDepthGate = NSLock()
    private var sharedDepths: MTLBuffer?

    init(
        program: MetalDepthPipeline, views: UnsafePointer<Float>, viewCount: Int, gray: UnsafePointer<Float>,
        grayCount: Int
    )
        throws
    {
        let device = program.device
        guard let queue = device.makeCommandQueue() else {
            throw Self.failure("Could not create Metal depth command queue")
        }
        self.device = device
        self.queue = queue
        self.viewCount = viewCount
        pipeline = program.pipeline
        supported = program.supported
        summary = program.summary
        guard
            let viewBuffer = device.makeBuffer(bytes: views, length: viewCount * 24 * 4, options: .storageModeShared),
            let grayBuffer = device.makeBuffer(bytes: gray, length: grayCount * 4, options: .storageModeShared)
        else {
            throw Self.failure("Could not allocate Metal image buffers")
        }
        self.views = viewBuffer
        self.gray = grayBuffer
    }

    func calculate(
        jobs: UnsafePointer<Float>, sampleCount: Int, depths: UnsafePointer<Float>, planeCount: Int, depthStride: Int,
        output: UnsafeMutablePointer<Float>, slot: Int, reduce: Bool, screen: Bool, gpuMilliseconds: inout Double
    ) throws -> Bool {
        let batch = batches[slot]
        let costCount = sampleCount * planeCount
        // One SIMD group owns all planes of a screened pixel. Keep the
        // ordinary kernel on hardware with a different execution width.
        let window = 32
        let canScreen = screen && planeCount % window == 0
        let aligned =
            supported?.threadExecutionWidth == window && (supported?.maxTotalThreadsPerThreadgroup ?? 0) >= window
        let screeningPipeline = canScreen && aligned ? supported : nil
        let screened = screeningPipeline != nil
        let costPipeline = screeningPipeline ?? pipeline
        let limit = min(256, costPipeline.maxTotalThreadsPerThreadgroup)
        let threads = screened ? limit / window * window : limit
        let jobBytes = sampleCount * (screened ? 33 : 32) * 4
        let jobBuffer = try reusable(&batch.jobs, bytes: jobBytes)
        let depthBuffer: MTLBuffer
        if depthStride == 0 {
            depthBuffer = try sharedPlanes(depths, count: planeCount)
        } else {
            depthBuffer = try reusable(&batch.localOrSummary, bytes: costCount * 4)
            memcpy(depthBuffer.contents(), depths, costCount * 4)
        }
        let costBuffer = try reusable(&batch.costs, bytes: costCount * 4)
        memcpy(jobBuffer.contents(), jobs, jobBytes)
        guard let command = queue.makeCommandBuffer(), let encoder = command.makeComputeCommandEncoder()
        else {
            throw Self.failure("Could not allocate Metal batch buffers or command")
        }
        encoder.setComputePipelineState(costPipeline)
        for (index, buffer) in [views, gray, jobBuffer, depthBuffer, costBuffer].enumerated() {
            encoder.setBuffer(buffer, offset: 0, index: index)
        }
        let counts = [UInt32(sampleCount), UInt32(planeCount), UInt32(viewCount), UInt32(depthStride)]
        counts.withUnsafeBytes { raw in
            encoder.setBytes(raw.baseAddress!, length: raw.count, index: 5)
        }
        encoder.dispatchThreads(
            MTLSize(width: screened ? sampleCount * window : costCount, height: 1, depth: 1),
            threadsPerThreadgroup: MTLSize(width: threads, height: 1, depth: 1)
        )
        encoder.endEncoding()
        let stride = 4 + (planeCount + 31) / 32
        let summaryCount = sampleCount * stride
        var reducedOutput: MTLBuffer?
        if reduce, depthStride == 0, let summary, stride < planeCount {
            let records = try reusable(&batch.localOrSummary, bytes: summaryCount * 4)
            let fallback = try reusable(&batch.fallback, bytes: 4)
            memset(fallback.contents(), 0, 4)
            guard let reduction = command.makeComputeCommandEncoder() else {
                throw Self.failure("Could not allocate stereo summary encoder")
            }
            reduction.setComputePipelineState(summary)
            reduction.setBuffer(costBuffer, offset: 0, index: 0)
            reduction.setBuffer(records, offset: 0, index: 1)
            reduction.setBuffer(fallback, offset: 0, index: 2)
            var planes = UInt32(planeCount)
            reduction.setBytes(&planes, length: 4, index: 3)
            reduction.dispatchThreads(
                MTLSize(width: sampleCount, height: 1, depth: 1),
                threadsPerThreadgroup: MTLSize(
                    width: min(128, summary.maxTotalThreadsPerThreadgroup), height: 1, depth: 1)
            )
            reduction.endEncoding()
            reducedOutput = records
        }
        command.commit()
        command.waitUntilCompleted()
        guard command.status == .completed else {
            throw command.error ?? Self.failure("Metal command did not complete")
        }
        if command.gpuStartTime > 0, command.gpuEndTime >= command.gpuStartTime {
            gpuMilliseconds = (command.gpuEndTime - command.gpuStartTime) * 1000
        }
        if let records = reducedOutput, let fallback = batch.fallback,
            fallback.contents().load(as: UInt32.self) == 0
        {
            memcpy(output, records.contents(), summaryCount * 4)
            return true
        }
        output.update(from: costBuffer.contents().assumingMemoryBound(to: Float.self), count: costCount)
        return false
    }

    private func sharedPlanes(_ depths: UnsafePointer<Float>, count: Int) throws -> MTLBuffer {
        sharedDepthGate.lock()
        defer { sharedDepthGate.unlock() }
        let bytes = count * MemoryLayout<Float>.stride
        if let sharedDepths, sharedDepths.length == bytes, memcmp(sharedDepths.contents(), depths, bytes) == 0 {
            return sharedDepths
        }
        guard let buffer = device.makeBuffer(bytes: depths, length: bytes, options: .storageModeShared) else {
            throw Self.failure("Could not allocate shared depth planes")
        }
        // Never overwrite a buffer that another command may still be reading.
        // The command encoder retains its buffer if the next level replaces it.
        sharedDepths = buffer
        return buffer
    }

    private func reusable(_ buffer: inout MTLBuffer?, bytes: Int) throws -> MTLBuffer {
        if let buffer, buffer.length >= bytes { return buffer }
        guard let replacement = device.makeBuffer(length: bytes, options: .storageModeShared) else {
            throw Self.failure("Could not allocate Metal batch storage")
        }
        buffer = replacement
        return replacement
    }

    static func failure(_ message: String) -> NSError {
        NSError(domain: "Echo.Depth.Metal", code: 1, userInfo: [NSLocalizedDescriptionKey: message])
    }
}
