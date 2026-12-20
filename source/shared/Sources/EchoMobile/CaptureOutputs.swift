import Foundation

public struct CaptureOutputs: Codable, Sendable {
    public var activeID: String?
    public var outputs: [SharedOutput] = []
    public var settings: [String: SharedSetting] = [:]
    public var polygons: [SharedPolygon] = []
    public var configurations: [String: CaptureProcessingConfiguration] = [:]
    public var targets: [String: String] = [:]
    public var refinements: [String: Bool] = [:]
    public private(set) var baseline: SharedProjectSnapshot?
    public private(set) var lastSync: Date?
    public private(set) var desktopName: String?
    public var active: SharedOutput? { outputs.first { $0.id == activeID } }

    public init() {}

    public mutating func add(name: String, configuration: CaptureProcessingConfiguration) throws {
        let source = active
        var output = source ?? SharedOutput(name: name)
        output.id = UUID().uuidString
        output.name = name
        if let activeID {
            targets[output.id] = targets[activeID]
            refinements[output.id] = refinements[activeID]
        }
        outputs.append(output)
        activeID = output.id
        if source != nil {
            configurations[output.id] = configuration
        } else {
            try configure(configuration)
        }
    }

    mutating func configure(_ configuration: CaptureProcessingConfiguration) throws {
        guard let index = outputs.firstIndex(where: { $0.id == activeID }) else { return }
        let id = outputs[index].id
        let previous = configurations[id] ?? CaptureProcessingConfiguration()
        if configuration.polygon != previous.polygon {
            let explicit = outputs[index].hasExplicitClipping
            if explicit {
                outputs[index].usesClipFilters = true
                outputs[index].filters.removeAll { $0.kind == "clip" && $0.polygonMode == "include" }
            }
            outputs[index].geoPolygonIds = []
            if let polygon = configuration.polygon, polygon.mode == 1 {
                try polygon.validate()
                let crop = SharedPolygon(id: UUID().uuidString, name: outputs[index].name, vertices: polygon.vertices)
                polygons.append(crop)
                if explicit {
                    var filter = SharedFilter(kind: "clip")
                    filter.polygonMode = "include"
                    filter.polygonIds = [crop.id]
                    outputs[index].filters.append(filter)
                } else {
                    outputs[index].geoPolygonIds = [crop.id]
                }
            }
        }
        if configuration.settings != previous.settings {
            let old = try sharedValues(previous.settings)
            let new = try sharedValues(configuration.settings)
            var values = outputs[index].settings ?? settings
            for (key, value) in new where old[key] != value && (settings.isEmpty || settings[key] != nil) {
                values[key] = value
            }
            if values != (outputs[index].settings ?? settings) { outputs[index].settings = values }
        }
        configurations[id] = configuration
    }

    private func sharedValues(_ settings: PhoneProcessingSettings) throws -> [String: SharedSetting] {
        var values = try JSONDecoder().decode([String: SharedSetting].self, from: JSONEncoder().encode(settings))
        values["featureWidth"] = values.removeValue(forKey: "imageDimension")
        for key in [
            "photoLimit", "maximumSeconds", "fusionSamples", "fusionMemoryBudgetMb", "localReconstruction",
            "smartLinking",
        ] {
            values[key] = nil
        }
        return values
    }

    public mutating func refreshCrop(for output: SharedOutput) {
        var configuration = configurations[output.id] ?? CaptureProcessingConfiguration()
        let crops = output.crops(in: polygons)
        if crops.count == 1, let crop = crops.first {
            var polygon = ProcessingPolygon(vertices: crop.vertices)
            polygon.id = crop.id
            configuration.polygon = (try? polygon.validate()) != nil ? polygon : nil
        } else if configuration.polygon?.mode == 1 {
            configuration.polygon = nil
        }
        configurations[output.id] = configuration
    }

    public mutating func accept(
        _ snapshot: SharedProjectSnapshot, name: String, copies: [String: String] = [:],
        pending: [String: [String]] = [:]
    ) {
        for (original, copy) in copies {
            configurations[copy] = configurations[original]
            targets[copy] = targets[original]
            refinements[copy] = refinements[original]
            if activeID == original { activeID = copy }
        }
        outputs = snapshot.outputs
        for index in outputs.indices {
            if let missing = pending[outputs[index].id] {
                outputs[index].imageIds = (outputs[index].imageIds ?? []) + missing
            }
        }
        polygons = snapshot.polygons
        for output in outputs { refreshCrop(for: output) }
        settings = snapshot.settings
        baseline = snapshot
        desktopName = name
        lastSync = Date()
        if active == nil { activeID = nil }
    }
}
