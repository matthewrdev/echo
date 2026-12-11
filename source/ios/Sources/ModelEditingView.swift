import CoreImage
import EchoMobile
import SceneKit
import SwiftUI

struct ModelEditingView: View {
    let saved: SavedDesktopReview
    let library: FileReviewLibrary
    @State private var tab = ModelEditingTab.crop
    @State private var mesh: MobileMesh?
    @State private var measurement: [SCNVector3] = []
    @State private var colourBefore: MobileMesh?
    @State private var showingBefore = false
    @State private var previous: MobileMesh?
    @State private var scene: SCNScene?
    @State private var inspection: MobileMeshInspection?
    @State private var lower = SIMD3<Double>(repeating: 0)
    @State private var upper = SIMD3<Double>(repeating: 1)
    @State private var exposure = 0.0
    @State private var temperature = 0.0
    @State private var saturation = 1.0
    @State private var compact = false
    @State private var busy = false
    @State private var error: String?
    @State private var exported: URL?
    @State private var colour = ModelColourAdjustment(context: CIContext())

    var body: some View {
        VStack(spacing: 0) {
            if let scene {
                ReviewViewport(
                    scene: scene, onSelect: { _ in }, onMeasurePoint: tab == .measurements ? measure : nil,
                    onCropDrag: moveCropHandle
                ).frame(minHeight: 220)
            } else {
                ProgressView("Loading model…")
            }
            HStack(spacing: 8) {
                Picker("Editing tool", selection: $tab) {
                    ForEach(ModelEditingTab.allCases, id: \.self) { Text($0.rawValue).tag($0) }
                }.pickerStyle(.segmented).accessibilityIdentifier("model-editing-tabs")
                tabAction.frame(width: 44, height: 44)
            }.padding(.horizontal, 12).padding(.vertical, 4)
            Form {
                if let inspection {
                    if tab == .measurements {
                        Section {
                            if measurement.count == 2 {
                                let distance = simd_length(SIMD3<Float>(measurement[1]) - SIMD3<Float>(measurement[0]))
                                LabeledContent(
                                    "Distance",
                                    value: String(
                                        format: "%.3f %@", distance, saved.review.georeferenced ? "m" : "units"))
                            } else {
                                Text("Tap two points on the model to measure a distance.").font(.caption)
                            }
                            Button("Clear measurement") {
                                measurement = []
                                updateMeasurement()
                            }.disabled(measurement.isEmpty)
                            LabeledContent("Triangles", value: inspection.triangles.formatted())
                            LabeledContent(
                                "Area",
                                value: String(
                                    format: "%.3f %@", inspection.surfaceArea,
                                    saved.review.georeferenced ? "m²" : "units²")
                            )
                            LabeledContent(
                                "Dimensions",
                                value: String(
                                    format: "%.2f × %.2f × %.2f %@", inspection.bounds.size.x, inspection.bounds.size.y,
                                    inspection.bounds.size.z, saved.review.georeferenced ? "m" : "units"))
                            Text(
                                saved.review.georeferenced
                                    ? "GPS-derived scale; accuracy depends on capture and alignment."
                                    : "Local reconstruction has arbitrary scale. These are model units, not metres."
                            ).font(.caption)
                        }
                    }
                    if tab == .crop {
                        Section {
                            Text("Drag the coloured face anchors in the viewer, or adjust the bounds below.").font(
                                .caption)
                            ForEach(0..<3, id: \.self) { axis in
                                Text(["Width", "Height", "Depth"][axis]).font(.caption)
                                Slider(
                                    value: Binding(
                                        get: { lower[axis] },
                                        set: {
                                            lower[axis] = min($0, upper[axis] - 0.01)
                                            updateBox()
                                        }), in: 0...0.99
                                )
                                .accessibilityLabel(["Minimum width", "Minimum height", "Minimum depth"][axis])
                                Slider(
                                    value: Binding(
                                        get: { upper[axis] },
                                        set: {
                                            upper[axis] = max($0, lower[axis] + 0.01)
                                            updateBox()
                                        }), in: 0.01...1
                                )
                                .accessibilityLabel(["Maximum width", "Maximum height", "Maximum depth"][axis])
                            }
                            Text(
                                "Keeps triangles entirely inside the box. Boundary triangles are removed; cuts remain open."
                            ).font(.caption)
                        }
                    }
                    if tab == .colour {
                        Section {
                            if colourBefore != nil {
                                Toggle("Show before colour changes", isOn: $showingBefore)
                            }
                            Text("Exposure").font(.caption)
                            Slider(value: $exposure, in: -2...2).accessibilityLabel("Exposure")
                            Text("White balance").font(.caption)
                            Slider(value: $temperature, in: -2000...2000).accessibilityLabel("White balance")
                            Text("Saturation").font(.caption)
                            Slider(value: $saturation, in: 0...2).accessibilityLabel("Saturation")
                            Toggle("Compact texture · 1K JPEG", isOn: $compact)
                        }
                    }
                    if tab == .export {
                        Section {
                            Button("Undo last edit") {
                                if let previous {
                                    self.previous = mesh
                                    replace(previous)
                                }
                            }.disabled(previous == nil)
                            if let exported { ShareLink("Share edited GLB", item: exported) }
                        }
                    }
                }
                if busy { ProgressView() }
                if let error { Text(error).foregroundStyle(.red) }
            }.disabled(busy)
        }
        .navigationTitle("Edit & measure")
        .onChange(of: tab) { _, _ in
            if tab != .colour { showingBefore = false }
            updateBox()
            updateMeasurement()
        }
        .onChange(of: showingBefore) { _, _ in
            if let displayed = showingBefore ? colourBefore : mesh {
                scene = try? ReviewSceneFactory().make(review: saved.review, mesh: displayed, camerasVisible: false)
                updateBox()
            }
        }
        .task {
            do {
                let url = saved.modelURL
                let loaded = try await Task.detached { try MobileMeshReader().read(url) }.value
                replace(loaded)
            } catch { self.error = error.localizedDescription }
        }
    }

    private var tabAction: some View {
        Group {
            switch tab {
            case .crop:
                Button("Apply crop", systemImage: "checkmark") { applyCrop() }
            case .colour:
                Button("Preview colour changes", systemImage: "checkmark") { applyColour() }
            case .export:
                Button("Save edited copy", systemImage: "square.and.arrow.down") { save() }
            case .measurements:
                Color.clear
            }
        }
        .labelStyle(.iconOnly).buttonStyle(.bordered).buttonBorderShape(.circle)
        .disabled(busy || mesh == nil)
        .accessibilityIdentifier("model-tab-action")
    }

    private func measure(_ point: SCNVector3) {
        if measurement.count == 2 { measurement = [] }
        measurement.append(point)
        updateMeasurement()
    }

    private func updateMeasurement() {
        guard let scene else { return }
        scene.rootNode.childNode(withName: "measurement", recursively: false)?.removeFromParentNode()
        guard tab == .measurements else { return }
        let root = SCNNode()
        root.name = "measurement"
        let radius = max(0.0001, (inspection?.bounds.size.max() ?? 1) * 0.012)
        for point in measurement {
            let sphere = SCNSphere(radius: radius)
            sphere.firstMaterial?.diffuse.contents = UIColor.systemYellow
            sphere.firstMaterial?.lightingModel = .constant
            sphere.firstMaterial?.readsFromDepthBuffer = false
            let node = SCNNode(geometry: sphere)
            node.position = point
            root.addChildNode(node)
        }
        if measurement.count == 2 {
            let line = SCNGeometry(
                sources: [SCNGeometrySource(vertices: measurement)],
                elements: [SCNGeometryElement(indices: [Int32(0), 1], primitiveType: .line)])
            line.firstMaterial?.diffuse.contents = UIColor.systemYellow
            line.firstMaterial?.lightingModel = .constant
            line.firstMaterial?.readsFromDepthBuffer = false
            root.addChildNode(SCNNode(geometry: line))
        }
        scene.rootNode.addChildNode(root)
    }

    private func cropBounds() -> MobileMeshBounds? {
        guard let bounds = inspection?.bounds else { return nil }
        return MobileMeshBounds(
            minimum: bounds.minimum + bounds.size * lower, maximum: bounds.minimum + bounds.size * upper)
    }

    private func updateBox() {
        guard let bounds = cropBounds(), let scene else { return }
        scene.rootNode.childNode(withName: "crop-box", recursively: false)?.removeFromParentNode()
        scene.rootNode.childNode(withName: "crop-handles", recursively: false)?.removeFromParentNode()
        guard tab == .crop else { return }
        let handles = SCNNode()
        handles.name = "crop-handles"
        let radius = max(0.0001, (inspection?.bounds.size.max() ?? 1) * 0.018)
        for index in 0..<6 {
            let axis = index / 2
            var position = (bounds.minimum + bounds.maximum) / 2
            position[axis] = index.isMultiple(of: 2) ? bounds.minimum[axis] : bounds.maximum[axis]
            let sphere = SCNSphere(radius: radius)
            let material = SCNMaterial()
            material.diffuse.contents = [UIColor.systemRed, .systemGreen, .systemBlue][axis]
            material.lightingModel = .constant
            material.readsFromDepthBuffer = false
            sphere.materials = [material]
            let handle = SCNNode(geometry: sphere)
            handle.name = "crop-handle-\(index)"
            handle.position = SCNVector3(position.x, position.y, position.z)
            handle.renderingOrder = 100
            handles.addChildNode(handle)
        }
        scene.rootNode.addChildNode(handles)
        let box = SCNBox(width: bounds.size.x, height: bounds.size.y, length: bounds.size.z, chamferRadius: 0)
        let material = SCNMaterial()
        material.diffuse.contents = UIColor.systemOrange
        material.lightingModel = .constant
        material.fillMode = .lines
        box.materials = [material]
        let node = SCNNode(geometry: box)
        node.name = "crop-box"
        let centre = (bounds.minimum + bounds.maximum) / 2
        node.position = SCNVector3(centre.x, centre.y, centre.z)
        scene.rootNode.addChildNode(node)
    }

    private func moveCropHandle(_ name: String, _ position: SCNVector3) {
        guard tab == .crop, let index = Int(name.replacingOccurrences(of: "crop-handle-", with: "")),
            (0..<6).contains(index), let bounds = inspection?.bounds
        else { return }
        let axis = index / 2
        guard bounds.size[axis] > 0 else { return }
        let coordinate = [Double(position.x), Double(position.y), Double(position.z)][axis]
        let fraction = (coordinate - bounds.minimum[axis]) / bounds.size[axis]
        if index.isMultiple(of: 2) {
            lower[axis] = max(0, min(fraction, upper[axis] - 0.01))
        } else {
            upper[axis] = min(1, max(fraction, lower[axis] + 0.01))
        }
        updateBox()
    }

    private func replace(_ value: MobileMesh) {
        measurement = []
        showingBefore = false
        mesh = value
        inspection = MobileMeshInspection(mesh: value)
        lower = .zero
        upper = SIMD3(repeating: 1)
        scene = try? ReviewSceneFactory().make(review: saved.review, mesh: value, camerasVisible: false)
        exported = nil
        updateBox()
    }

    private func applyCrop() {
        guard let mesh, let bounds = cropBounds() else { return }
        busy = true
        Task {
            defer { busy = false }
            do {
                let cropped = try await Task.detached { try MobileMeshEditing.crop(mesh, bounds: bounds) }.value
                previous = mesh
                colourBefore = nil
                replace(cropped)
                error = nil
            } catch { self.error = error.localizedDescription }
        }
    }

    private func applyColour() {
        guard let mesh else { return }
        do {
            let adjusted = try colour.apply(
                mesh, exposure: exposure, temperature: temperature, saturation: saturation, compact: compact)
            previous = mesh
            colourBefore = mesh
            replace(adjusted)
            exposure = 0
            temperature = 0
            saturation = 1
            compact = false
            error = nil
        } catch { self.error = error.localizedDescription }
    }

    private func save() {
        guard let mesh else { return }
        do {
            let mime = mesh.texture.starts(with: [0x89, 0x50, 0x4e, 0x47]) ? "image/png" : "image/jpeg"
            let result = try library.saveEditedModel(mesh, source: saved, textureMimeType: mime)
            exported = result.modelURL
            error = nil
        } catch { self.error = error.localizedDescription }
    }
}
