import SceneKit

package struct SurveyRequest: Decodable {
    let input: String
    let output: String
    let mode: String
    let view: ModelRenderView?
    let date: String?
    let latitude: Double?
    let longitude: Double?
    let reference: String?
    let tolerance: Double?
    let level: Double?
    let interval: Double?
    let angle: Double?

    package func render() throws -> SurveyResult {
        let destination = URL(fileURLWithPath: output)
        let isSlice = mode == "section" || mode == "contours"
        guard destination.pathExtension.lowercased() == (isSlice ? "csv" : "png"),
            !FileManager.default.fileExists(atPath: destination.path)
        else {
            throw ModelRenderError(message: "Choose a new output path with a \(isSlice ? "CSV" : "PNG") extension.")
        }
        if mode == "splat" {
            let cloud = try SplatCloud(data: Data(contentsOf: URL(fileURLWithPath: input), options: .mappedIfSafe))
            let data = try SplatRenderer(cloud: cloud).png(camera: SplatCamera(view: view ?? .front))
            try data.write(to: destination, options: .withoutOverwriting)
            return SurveyResult(
                output: output, mode: mode, segments: nil, sunlitFraction: nil, outsideToleranceFraction: nil)
        }
        let asset = try GlbAssetReader().read(URL(fileURLWithPath: input))
        guard !asset.surface.faces.isEmpty, asset.surface.vertices.allSatisfy({ $0.allSatisfy(\.isFinite) }) else {
            throw ModelRenderError(message: "Choose a finite, nonempty Echo GLB.")
        }
        let geometry = SurfaceGeometryBuilder().make(
            surface: asset.surface, uvs: asset.uvs, texture: asset.image,
            mode: mode == "inclination" ? .inclination : .textured)
        guard let reader = MeshSectionReader(geometry) else {
            throw ModelRenderError(message: "Unsupported triangle format.")
        }
        var count: Int?
        var lit: Double?
        var outside: Double?
        let data: Data
        if isSlice {
            guard let level else { throw ModelRenderError(message: "Supply a section level.") }
            if mode == "contours", interval == nil || angle != nil {
                throw ModelRenderError(message: "Contours require an interval and a horizontal plane.")
            }
            let normal = angle.map { SIMD3(cos($0 * .pi / 180), 0, sin($0 * .pi / 180)) } ?? SIMD3(0, 1, 0)
            let lines = try reader.slice(normal: normal, level: level, interval: mode == "contours" ? interval : nil)
            count = lines.count
            data = MeshSection.csv(lines)
        } else {
            let node = SCNNode(geometry: geometry)
            switch mode {
            case "sun":
                guard let latitude, let longitude, abs(latitude) <= 90, abs(longitude) <= 180,
                    let date, let instant = ISO8601DateFormatter().date(from: date)
                else {
                    throw ModelRenderError(
                        message: "Supply latitude, longitude and an ISO 8601 timestamp including time zone.")
                }
                let sun = SunDirection.vector(
                    at: instant, origin: GeoPosition(latitude: latitude, longitude: longitude))
                let result = try SurveyOverlay.build(reader, sun: sun, reference: nil, tolerance: 0)
                lit = result.fraction
                node.geometry = result.geometry
            case "change":
                guard let reference, let tolerance, tolerance > 0 else {
                    throw ModelRenderError(message: "Supply a reference GLB and positive tolerance.")
                }
                let result = try SurveyOverlay.build(
                    reader, sun: nil, reference: URL(fileURLWithPath: reference), tolerance: tolerance)
                outside = result.fraction
                node.geometry = result.geometry
            case "orthographic", "inclination": break
            default: throw ModelRenderError(message: "Unknown survey mode.")
            }
            let camera = SCNNode()
            camera.camera = SCNCamera()
            let direction = view ?? .front
            SceneBounds(positions: asset.surface.vertices).fit(
                camera: camera, size: CGSize(width: 4096, height: 4096), offset: direction.offset, up: direction.up)
            data = try OrthographicImage().render(artifact: node, camera: camera)
        }
        try data.write(to: destination, options: .withoutOverwriting)
        return SurveyResult(
            output: output, mode: mode, segments: count, sunlitFraction: lit, outsideToleranceFraction: outside)
    }
}
