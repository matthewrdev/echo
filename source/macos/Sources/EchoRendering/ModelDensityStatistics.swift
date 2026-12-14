import EchoDensity
import Foundation

package struct ModelDensityStatistics: Codable {
    package let scope: String
    package let scale: String
    package let unit: String
    package let minimum: Double
    package let average: Double
    package let maximum: Double
    package let ticks: [Double]
    package let validTriangles: Int

    init(request: ModelRenderRequest, density: TexelDensity, scale: TexelDensityScale) throws {
        let metric = request.metricScale ?? Self.isReferenced(request.input)
        let units: TexelDensityUnit?
        switch request.densityUnit ?? (metric ? "m" : "unit") {
        case "m": units = .metre
        case "cm": units = .centimetre
        case "cm2": units = .squareCentimetre
        case "unit": units = nil
        default: throw ModelRenderError(message: "Unknown density unit.")
        }
        guard metric || units == nil else {
            throw ModelRenderError(message: "Model scale unknown. Use --density-unit unit.")
        }
        func convert(_ value: Double) -> Double { units?.convert(value) ?? value }
        scope = "model"
        self.scale = scale == .absolute ? "absolute" : "auto"
        unit = units?.rawValue ?? "texels/unit"
        minimum = convert(density.range.lowerBound)
        average = convert(density.average)
        maximum = convert(density.range.upperBound)
        ticks = scale.ticks.map(convert)
        validTriangles = density.perFace.count(where: { $0.isFinite })
    }

    private static func isReferenced(_ input: String) -> Bool {
        let sidecar = URL(fileURLWithPath: input).deletingPathExtension().appendingPathExtension("geo.json")
        guard let size = try? sidecar.resourceValues(forKeys: [.fileSizeKey]).fileSize, size <= 8 * 1024 * 1024,
            let data = try? Data(contentsOf: sidecar),
            let metadata = try? JSONSerialization.jsonObject(with: data) as? [String: Any]
        else { return false }
        return metadata["schemaVersion"] as? Int == 1 && metadata["referenced"] as? Bool == true
    }
}
