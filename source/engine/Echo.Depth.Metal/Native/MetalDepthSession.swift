import Foundation
import Metal

final class MetalDepthSession {
    let device: MTLDevice
    let queue: MTLCommandQueue
    let pipeline: MTLComputePipelineState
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
        output: UnsafeMutablePointer<Float>, slot: Int
    ) throws -> Double {
        let batch = batches[slot]
        let costCount = sampleCount * planeCount
        let jobBuffer = try reusable(&batch.jobs, bytes: sampleCount * 32 * 4)
        let depthBuffer: MTLBuffer
        if depthStride == 0 {
            depthBuffer = try sharedPlanes(depths, count: planeCount)
        } else {
            depthBuffer = try reusable(&batch.depths, bytes: costCount * 4)
            memcpy(depthBuffer.contents(), depths, costCount * 4)
        }
        let costBuffer = try reusable(&batch.costs, bytes: costCount * 4)
        memcpy(jobBuffer.contents(), jobs, sampleCount * 32 * 4)
        guard let command = queue.makeCommandBuffer(), let encoder = command.makeComputeCommandEncoder()
        else {
            throw Self.failure("Could not allocate Metal batch buffers or command")
        }
        encoder.setComputePipelineState(pipeline)
        for (index, buffer) in [views, gray, jobBuffer, depthBuffer, costBuffer].enumerated() {
            encoder.setBuffer(buffer, offset: 0, index: index)
        }
        let counts = [UInt32(sampleCount), UInt32(planeCount), UInt32(viewCount), UInt32(depthStride)]
        counts.withUnsafeBytes { raw in
            encoder.setBytes(raw.baseAddress!, length: raw.count, index: 5)
        }
        encoder.dispatchThreads(
            MTLSize(width: costCount, height: 1, depth: 1),
            threadsPerThreadgroup: MTLSize(width: min(256, pipeline.maxTotalThreadsPerThreadgroup), height: 1, depth: 1)
        )
        encoder.endEncoding()
        command.commit()
        command.waitUntilCompleted()
        guard command.status == .completed else {
            throw command.error ?? Self.failure("Metal command did not complete")
        }
        output.update(from: costBuffer.contents().assumingMemoryBound(to: Float.self), count: costCount)
        if command.gpuStartTime > 0, command.gpuEndTime >= command.gpuStartTime {
            return (command.gpuEndTime - command.gpuStartTime) * 1000
        }
        return 0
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
