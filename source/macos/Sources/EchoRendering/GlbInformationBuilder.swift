import Foundation
import ImageIO

enum GlbInformationBuilder {
    static func build(_ container: GlbContainer) throws -> GlbInformation {
        let root = container.root
        let asset = root["asset"] as? [String: Any] ?? [:]
        let meshes = objects(root, "meshes")
        let nodes = objects(root, "nodes")
        let accessors = objects(root, "accessors")
        let materials = objects(root, "materials")
        let images = objects(root, "images")
        let textures = objects(root, "textures")
        let primitives = meshes.flatMap { objects($0, "primitives") }
        let overview = GlbInformationEntry(
            title: "File",
            fields: [
                field("glTF version", asset["version"]), field("Generator", asset["generator"]),
                field("Copyright", asset["copyright"]),
                field("File size", bytes(container.data.count)), field("JSON chunk", bytes(container.jsonBytes)),
                field("Binary chunk", bytes(container.binaryRange.count)),
                field("Scenes / nodes", "\(objects(root, "scenes").count) / \(nodes.count)"),
                field("Meshes / primitives", "\(meshes.count) / \(primitives.count)"),
                field("Materials / textures / images", "\(materials.count) / \(textures.count) / \(images.count)"),
                field("Animations / skins", "\(objects(root, "animations").count) / \(objects(root, "skins").count)"),
                field("Extensions used", joined(root["extensionsUsed"])),
                field("Extensions required", joined(root["extensionsRequired"])),
            ])
        let sceneEntries = objects(root, "scenes").enumerated().map { index, scene in
            GlbInformationEntry(
                title: name(scene, kind: "Scene", index: index),
                fields: [
                    field("Default scene", (root["scene"] as? Int) == index ? "Yes" : "No"),
                    field("Root node indices", joined(scene["nodes"])),
                ])
        }
        let meshEntries = meshes.enumerated().flatMap { meshIndex, mesh in
            objects(mesh, "primitives").enumerated().map { primitiveIndex, primitive in
                meshEntry(
                    mesh, primitive: primitive, meshIndex: meshIndex, primitiveIndex: primitiveIndex,
                    accessors: accessors, nodes: nodes)
            }
        }
        let materialEntries = materials.enumerated().map { index, material in
            let pbr = material["pbrMetallicRoughness"] as? [String: Any] ?? [:]
            let slots = [
                "baseColorTexture", "metallicRoughnessTexture", "normalTexture", "occlusionTexture", "emissiveTexture",
            ]
            var fields = [
                field("Primitives using material", primitives.filter { $0["material"] as? Int == index }.count),
                field("Alpha mode", material["alphaMode"] ?? "OPAQUE"),
                field("Double sided", material["doubleSided"] ?? false),
                field("Base colour factor", joined(pbr["baseColorFactor"] ?? [1, 1, 1, 1])),
                field("Metallic / roughness", "\(pbr["metallicFactor"] ?? 1) / \(pbr["roughnessFactor"] ?? 1)"),
                field(
                    "Extensions",
                    (material["extensions"] as? [String: Any] ?? [:]).keys.sorted().joined(separator: ", ")),
            ]
            for slot in slots {
                if let binding = (pbr[slot] ?? material[slot]) as? [String: Any] {
                    fields.append(
                        field(slot, "Texture \(binding["index"] ?? "?") · TEXCOORD_\(binding["texCoord"] ?? 0)"))
                }
            }
            return GlbInformationEntry(title: name(material, kind: "Material", index: index), fields: fields)
        }
        let imageEntries = images.enumerated().map { index, image in
            imageEntry(image, index: index, textures: textures, container: container)
        }
        let animationEntries = objects(root, "animations").enumerated().map { index, animation in
            let samplers = objects(animation, "samplers")
            let channels = objects(animation, "channels")
            let times = samplers.compactMap { sampler -> [String: Any]? in
                guard let input = sampler["input"] as? Int, accessors.indices.contains(input) else { return nil }
                return accessors[input]
            }
            let minimum = times.compactMap { ($0["min"] as? [Double])?.first }.min()
            let maximum = times.compactMap { ($0["max"] as? [Double])?.first }.max()
            let duration = minimum.flatMap { start in maximum.map { "\(($0 - start).formatted()) s" } }
            return GlbInformationEntry(
                title: name(animation, kind: "Animation", index: index),
                fields: [
                    field("Channels / samplers", "\(channels.count) / \(samplers.count)"),
                    field("Duration (accessor bounds)", duration),
                    field(
                        "Targets",
                        channels.compactMap { ($0["target"] as? [String: Any])?["path"] as? String }.joined(
                            separator: ", ")),
                    field(
                        "Interpolation",
                        samplers.map { $0["interpolation"] as? String ?? "LINEAR" }.joined(separator: ", ")),
                ])
        }
        let json = try JSONSerialization.data(
            withJSONObject: root, options: [.prettyPrinted, .sortedKeys, .withoutEscapingSlashes])
        let hasSceneFeatures = !objects(root, "animations").isEmpty || !objects(root, "skins").isEmpty
        let hasTransforms = nodes.contains {
            $0["matrix"] != nil || $0["translation"] != nil || $0["rotation"] != nil || $0["scale"] != nil
        }
        let partialPreview = meshes.count > 1 || primitives.count > 1 || hasSceneFeatures || hasTransforms
        return GlbInformation(
            sections: [
                GlbInformationSection(title: "Overview", entries: [overview]),
                GlbInformationSection(title: "Scenes", entries: sceneEntries),
                GlbInformationSection(title: "Meshes", entries: meshEntries),
                GlbInformationSection(title: "Materials", entries: materialEntries),
                GlbInformationSection(title: "Texture images", entries: imageEntries),
                GlbInformationSection(title: "Animations", entries: animationEntries),
            ], json: String(decoding: json, as: UTF8.self),
            previewNotice: partialPreview
                ? "Mesh and texture previews show the first mesh primitive in local coordinates. Scene transforms, other primitives, skins and animation are not previewed. Info describes the entire file."
                : nil)
    }

    private static func meshEntry(
        _ mesh: [String: Any], primitive: [String: Any], meshIndex: Int, primitiveIndex: Int,
        accessors: [[String: Any]], nodes: [[String: Any]]
    ) -> GlbInformationEntry {
        let attributes = primitive["attributes"] as? [String: Int] ?? [:]
        func accessor(_ index: Int?) -> [String: Any] {
            guard let index, accessors.indices.contains(index) else { return [:] }
            return accessors[index]
        }
        let positions = accessor(attributes["POSITION"])
        let vertices = positions["count"] as? Int ?? 0
        let indices = accessor(primitive["indices"] as? Int)["count"] as? Int
        let mode = primitive["mode"] as? Int ?? 4
        let count = indices ?? vertices
        let triangles = mode == 4 ? count / 3 : (mode == 5 || mode == 6 ? max(0, count - 2) : 0)
        let modes = ["Points", "Lines", "Line loop", "Line strip", "Triangles", "Triangle strip", "Triangle fan"]
        let referenced = Set(attributes.values).union((primitive["indices"] as? Int).map { [$0] } ?? [])
        let decodedBytes = referenced.reduce(0) { $0 + accessorBytes(accessor($1)) }
        let attributeText = attributes.keys.sorted().map { key in
            let value = accessor(attributes[key])
            return
                "\(key): \(value["type"] ?? "?") / \(componentName(value["componentType"] as? Int))\((value["normalized"] as? Bool == true) ? " normalized" : "")"
        }.joined(separator: "\n")
        return GlbInformationEntry(
            title: "\(name(mesh, kind: "Mesh", index: meshIndex)) · primitive \(primitiveIndex)",
            fields: [
                field("Topology", modes.indices.contains(mode) ? modes[mode] : "Unknown (\(mode))"),
                field("Vertices", vertices.formatted()),
                field("Indices", indices.map { $0.formatted() } ?? "Unindexed"),
                field("Triangles", triangles.formatted()),
                field("Node instances", nodes.filter { $0["mesh"] as? Int == meshIndex }.count),
                field("Material index", primitive["material"]), field("Attributes", attributeText),
                field("Decoded accessor bytes", bytes(decodedBytes)),
                field("Local minimum (declared)", joined(positions["min"])),
                field("Local maximum (declared)", joined(positions["max"])),
                field("Morph targets", objects(primitive, "targets").count),
                field(
                    "Extensions",
                    (primitive["extensions"] as? [String: Any] ?? [:]).keys.sorted().joined(separator: ", ")),
            ])
    }

    private static func imageEntry(
        _ image: [String: Any], index: Int, textures: [[String: Any]], container: GlbContainer
    ) -> GlbInformationEntry {
        var fields = [field("MIME type", image["mimeType"]), field("URI", image["uri"])]
        let references = textures.enumerated().filter { _, texture in
            if texture["source"] as? Int == index { return true }
            let extensions = texture["extensions"] as? [String: [String: Any]] ?? [:]
            return extensions.values.contains { $0["source"] as? Int == index }
        }.map { String($0.offset) }.joined(separator: ", ")
        fields.append(field("Texture indices", references))
        if let view = image["bufferView"] as? Int, let data = container.bufferView(view) {
            fields.append(field("Encoded size", bytes(data.count)))
            if let source = CGImageSourceCreateWithData(data as CFData, nil),
                let properties = CGImageSourceCopyPropertiesAtIndex(source, 0, nil) as? [CFString: Any],
                let width = properties[kCGImagePropertyPixelWidth] as? Int,
                let height = properties[kCGImagePropertyPixelHeight] as? Int
            {
                fields.append(field("Dimensions", "\(width) × \(height) px"))
                fields.append(field("RGBA8 memory (base level)", bytes(width * height * 4)))
            } else {
                fields.append(field("Dimensions", "Not available from this image codec"))
            }
        }
        return GlbInformationEntry(title: name(image, kind: "Image", index: index), fields: fields)
    }

    private static func accessorBytes(_ value: [String: Any]) -> Int {
        let components = ["SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4, "MAT2": 4, "MAT3": 9, "MAT4": 16]
        let sizes = [5120: 1, 5121: 1, 5122: 2, 5123: 2, 5125: 4, 5126: 4]
        let count = max(0, value["count"] as? Int ?? 0)
        let stride =
            (components[value["type"] as? String ?? ""] ?? 0) * (sizes[value["componentType"] as? Int ?? 0] ?? 0)
        let result = count.multipliedReportingOverflow(by: stride)
        return result.overflow ? 0 : result.partialValue
    }

    private static func componentName(_ value: Int?) -> String {
        [5120: "int8", 5121: "uint8", 5122: "int16", 5123: "uint16", 5125: "uint32", 5126: "float32"][value ?? 0]
            ?? "unknown"
    }

    private static func objects(_ value: [String: Any], _ key: String) -> [[String: Any]] {
        value[key] as? [[String: Any]] ?? []
    }

    private static func name(_ value: [String: Any], kind: String, index: Int) -> String {
        let prefix = "\(kind) \(index)"
        guard let name = value["name"] as? String, !name.isEmpty else { return prefix }
        return "\(prefix) — \(name)"
    }

    private static func joined(_ value: Any?) -> String {
        (value as? [Any])?.map { String(describing: $0) }.joined(separator: ", ") ?? "Not declared"
    }

    private static func field(_ label: String, _ value: Any?) -> GlbInformationField {
        let text = value.map { String(describing: $0) } ?? "Not declared"
        return GlbInformationField(label: label, value: text.isEmpty ? "None" : text)
    }

    private static func bytes(_ value: Int) -> String {
        "\(ByteCountFormatter.string(fromByteCount: Int64(value), countStyle: .file)) (\(value.formatted()) bytes)"
    }
}
