import AppKit
import Metal
import simd

package final class SplatRenderer {
    package let device: MTLDevice
    private let cloud: SplatCloud
    private let queue: MTLCommandQueue
    private let pipeline: MTLRenderPipelineState
    private let records: MTLBuffer
    private var sorted: MTLBuffer?
    private var direction: SIMD3<Float>?

    package init(cloud: SplatCloud) throws {
        guard let device = MTLCreateSystemDefaultDevice(), let queue = device.makeCommandQueue(),
            let buffer = cloud.records.withUnsafeBytes({ raw in
                device.makeBuffer(bytes: raw.baseAddress!, length: raw.count, options: .storageModeShared)
            })
        else { throw ModelRenderError(message: "Metal could not allocate the Gaussian cloud.") }
        self.device = device
        self.cloud = cloud
        self.queue = queue
        records = buffer
        let library = try device.makeLibrary(source: SplatShader.source, options: nil)
        let descriptor = MTLRenderPipelineDescriptor()
        descriptor.vertexFunction = library.makeFunction(name: "projectSplat")
        descriptor.fragmentFunction = library.makeFunction(name: "shadeSplat")
        let colour = descriptor.colorAttachments[0]!
        colour.pixelFormat = .bgra8Unorm
        colour.isBlendingEnabled = true
        colour.sourceRGBBlendFactor = .sourceAlpha
        colour.destinationRGBBlendFactor = .oneMinusSourceAlpha
        colour.sourceAlphaBlendFactor = .one
        colour.destinationAlphaBlendFactor = .oneMinusSourceAlpha
        pipeline = try device.makeRenderPipelineState(descriptor: descriptor)
    }

    package func draw(camera: SplatCamera, target: MTLTexture, drawable: MTLDrawable? = nil) throws {
        let axes = simd_float3x3(camera.orientation).columns
        if direction != axes.2 {
            let order = cloud.order(back: axes.2)
            guard
                let indices = order.withUnsafeBytes({ raw in
                    device.makeBuffer(bytes: raw.baseAddress!, length: raw.count, options: .storageModeShared)
                })
            else { throw ModelRenderError(message: "Could not sort Gaussian cloud.") }
            sorted = indices
            direction = axes.2
        }
        let size = SIMD2<Float>(Float(target.width), Float(target.height))
        let scale = min(size.x, size.y) * 0.48 * camera.zoom / cloud.radius
        let parameters = [
            SIMD4(axes.0, 0), SIMD4(axes.1, 0), SIMD4(cloud.centre, scale),
            SIMD4(2 / size.x, 2 / size.y, camera.pan.x, camera.pan.y),
        ]
        let pass = MTLRenderPassDescriptor()
        pass.colorAttachments[0].texture = target
        pass.colorAttachments[0].loadAction = .clear
        pass.colorAttachments[0].storeAction = .store
        pass.colorAttachments[0].clearColor = MTLClearColorMake(0.07, 0.08, 0.1, 1)
        guard let buffer = queue.makeCommandBuffer(), let encoder = buffer.makeRenderCommandEncoder(descriptor: pass)
        else {
            throw ModelRenderError(message: "Could not prepare Metal rendering.")
        }
        encoder.setRenderPipelineState(pipeline)
        encoder.setVertexBuffer(records, offset: 0, index: 0)
        encoder.setVertexBuffer(sorted, offset: 0, index: 1)
        parameters.withUnsafeBytes { raw in encoder.setVertexBytes(raw.baseAddress!, length: raw.count, index: 2) }
        encoder.drawPrimitives(type: .triangleStrip, vertexStart: 0, vertexCount: 4, instanceCount: cloud.count)
        encoder.endEncoding()
        if let drawable { buffer.present(drawable) }
        buffer.commit()
        if drawable == nil {
            buffer.waitUntilCompleted()
            if let error = buffer.error { throw error }
        }
    }

    package func png(camera: SplatCamera, size: Int = 2048) throws -> Data {
        let descriptor = MTLTextureDescriptor.texture2DDescriptor(
            pixelFormat: .bgra8Unorm, width: size, height: size, mipmapped: false)
        descriptor.usage = .renderTarget
        descriptor.storageMode = .shared
        guard let texture = device.makeTexture(descriptor: descriptor) else {
            throw ModelRenderError(message: "Cannot allocate render target.")
        }
        try draw(camera: camera, target: texture)
        let stride = size * 4
        var pixels = Data(count: size * stride)
        pixels.withUnsafeMutableBytes { raw in
            texture.getBytes(
                raw.baseAddress!, bytesPerRow: stride, from: MTLRegionMake2D(0, 0, size, size), mipmapLevel: 0)
        }
        guard let provider = CGDataProvider(data: pixels as CFData),
            let image = CGImage(
                width: size, height: size, bitsPerComponent: 8, bitsPerPixel: 32, bytesPerRow: stride,
                space: CGColorSpaceCreateDeviceRGB(),
                bitmapInfo: [.byteOrder32Little, CGBitmapInfo(rawValue: CGImageAlphaInfo.premultipliedFirst.rawValue)],
                provider: provider, decode: nil, shouldInterpolate: false, intent: .defaultIntent),
            let png = NSBitmapImageRep(cgImage: image).representation(using: .png, properties: [:])
        else {
            throw ModelRenderError(message: "Cannot encode Gaussian render.")
        }
        return png
    }
}
