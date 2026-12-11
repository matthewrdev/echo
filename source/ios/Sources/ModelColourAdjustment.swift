import CoreImage
import CoreImage.CIFilterBuiltins
import EchoMobile
import UIKit

struct ModelColourAdjustment {
    let context: CIContext

    func apply(_ mesh: MobileMesh, exposure: Double, temperature: Double, saturation: Double, compact: Bool) throws
        -> MobileMesh
    {
        guard let image = CIImage(data: mesh.texture) else { throw MobileError("The texture could not be read.") }
        let exposureFilter = CIFilter.exposureAdjust()
        exposureFilter.inputImage = image
        exposureFilter.ev = Float(exposure)
        let warmth = CIFilter.temperatureAndTint()
        warmth.inputImage = exposureFilter.outputImage
        warmth.neutral = CIVector(x: 6500, y: 0)
        warmth.targetNeutral = CIVector(x: 6500 + temperature, y: 0)
        let colour = CIFilter.colorControls()
        colour.inputImage = warmth.outputImage
        colour.saturation = Float(saturation)
        guard var output = colour.outputImage else { throw MobileError("Colour adjustment failed.") }
        if compact {
            let scale = min(1, 1024 / max(output.extent.width, output.extent.height))
            output = output.transformed(by: CGAffineTransform(scaleX: scale, y: scale))
        }
        guard let result = context.createCGImage(output, from: output.extent),
            let bytes = UIImage(cgImage: result).jpegData(compressionQuality: compact ? 0.75 : 0.95)
        else { throw MobileError("The adjusted texture could not be saved.") }
        return MobileMeshEditing.replacing(mesh, texture: bytes)
    }
}
