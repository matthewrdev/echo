import CoreImage
import EchoMobile
import SceneKit
import SwiftUI

struct ModelEditingView: View {
    let saved: SavedDesktopReview
    let library: FileReviewLibrary
    @State private var tab = ModelEditingTab.crop
    @State private var toolActive = false
    @State private var sheet: ModelEditorSheet?
    @State private var mesh: MobileMesh?
    @State private var measurement: [SCNVector3] = []
    @State private var colourBefore: MobileMesh?
    @State private var showingBefore = false
    @State private var history = MeshEditHistory()
    @State private var scene: SCNScene?
    @State private var inspection: MobileMeshInspection?
    @State private var topology: MeshTopology?
    @State private var lower = SIMD3<Double>(repeating: 0)
    @State private var upper = SIMD3<Double>(repeating: 1)
    @State private var exposure = 0.0
    @State private var temperature = 0.0
    @State private var saturation = 1.0
    @State private var compact = false
    @State private var scaleFactor = 1.0
    @State private var yawDegrees = 0.0
    @State private var knownDistance = 1.0
    @State private var coordinatesChanged = false
    @State private var busy = false
    @State private var error: String?
    @State private var exported: SavedDesktopReview?
    @State private var colour = ModelColourAdjustment(context: CIContext())

    var body: some View {
        ZStack {
            if let scene {
                ReviewViewport(
                    scene: scene, onSelect: { _ in }, additionalControls: AnyView(editingActions),
                    onMeasurePoint: toolActive && tab == .measurements ? measure : nil,
                    onCropDrag: moveCropHandle)
            } else {
                ProgressView("Loading model…")
            }
            if busy { ProgressView().padding().background(.regularMaterial, in: Capsule()) }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .overlay(alignment: .top) {
            if let error { Text(error).font(.caption).foregroundStyle(.red).padding().background(.regularMaterial) }
        }
        .sheet(item: $sheet) { item in
            NavigationStack {
                editorSheet(item)
                    .navigationTitle(item.rawValue).navigationBarTitleDisplayMode(.inline)
                    .toolbar { Button("Done") { sheet = nil } }
            }.presentationDetents([.medium, .large]).presentationDragIndicator(.visible)
        }
        .navigationTitle("Edit & measure")
        .onChange(of: sheet) { _, value in
            if value == .colour || value == .transform { toolActive = false }
            if value != .colour { showingBefore = false }
        }
        .onChange(of: tab) { _, _ in
            if tab != .colour { showingBefore = false }
            updateBox()
            updateMeasurement()
        }
        .onChange(of: toolActive) { _, _ in
            updateBox()
            updateMeasurement()
        }
        .onChange(of: showingBefore) { _, _ in
            if let displayed = showingBefore ? colourBefore : mesh {
                scene = try? editingScene(displayed)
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

    private var metricScale: Bool { EchoGlbMetadata(review: saved.review).scaleKnown && !coordinatesChanged }

    private var editingActions: some View {
        Group {
            Menu {
                Button("Crop", systemImage: "crop") {
                    tab = .crop
                    toolActive = true
                }
                Button("Measure distance", systemImage: "ruler") {
                    tab = .measurements
                    toolActive = true
                }
                Button("Colour", systemImage: "paintpalette") { sheet = .colour }
                Button("Scale and orientation", systemImage: "arrow.up.left.and.arrow.down.right") {
                    sheet = .transform
                }
                Button("Keep largest component", systemImage: "cube.transparent") { keepLargestComponent() }
                Button("Model information", systemImage: "info.circle") { sheet = .information }
            } label: {
                Image(systemName: "slider.horizontal.3")
            }
            .accessibilityLabel("Editing tools")
            if toolActive {
                if tab == .crop {
                    Button("Apply crop", systemImage: "checkmark") { applyCrop() }
                } else {
                    Button("Clear measurement", systemImage: "eraser") {
                        measurement = []
                        updateMeasurement()
                    }
                    .disabled(measurement.isEmpty)
                }
                Button("Finish tool", systemImage: "xmark") { toolActive = false }
            }
            Button("Undo edit", systemImage: "arrow.uturn.backward") { undo() }
                .disabled(!history.canUndo).keyboardShortcut("z")
            Button("Redo edit", systemImage: "arrow.uturn.forward") { redo() }
                .disabled(!history.canRedo).keyboardShortcut("z", modifiers: [.command, .shift])
            Button("Save edited copy", systemImage: "square.and.arrow.up") {
                save()
                if exported != nil { sheet = .export }
            }
        }.labelStyle(.iconOnly).disabled(busy || mesh == nil)
    }

    @ViewBuilder
    private func editorSheet(_ item: ModelEditorSheet) -> some View {
        switch item {
        case .export:
            if let exported { ModelExportView(saved: exported, library: library) }
        case .colour:
            Form {
                if colourBefore != nil { Toggle("Before changes", isOn: $showingBefore) }
                Section("Exposure") { Slider(value: $exposure, in: -2...2).accessibilityLabel("Exposure") }
                Section("White balance") {
                    Slider(value: $temperature, in: -2000...2000).accessibilityLabel("White balance")
                }
                Section("Saturation") { Slider(value: $saturation, in: 0...2).accessibilityLabel("Saturation") }
                Toggle("Compact texture · 1K JPEG", isOn: $compact)
                Button("Apply colour changes") { applyColour() }
            }
        case .transform:
            Form {
                if measurement.count == 2 {
                    LabeledContent("Known distance") {
                        TextField("Known distance", value: $knownDistance, format: .number)
                            .keyboardType(.decimalPad).multilineTextAlignment(.trailing)
                    }
                    Button("Scale to known distance") {
                        let measured = Double(simd_length(SIMD3<Float>(measurement[1]) - SIMD3<Float>(measurement[0])))
                        if measured > 0 { transform(scale: knownDistance / measured, yaw: 0) }
                    }.disabled(!knownDistance.isFinite || knownDistance <= 0)
                }
                LabeledContent("Scale multiplier") {
                    TextField("Scale multiplier", value: $scaleFactor, format: .number)
                        .keyboardType(.decimalPad).multilineTextAlignment(.trailing)
                }
                LabeledContent("Rotation (°)") {
                    TextField("Rotation", value: $yawDegrees, format: .number)
                        .keyboardType(.numbersAndPunctuation).multilineTextAlignment(.trailing)
                }
                Button("Apply") {
                    transform(scale: scaleFactor, yaw: yawDegrees)
                    sheet = nil
                }
            }
        case .information:
            Form {
                if let inspection {
                    LabeledContent("Triangles", value: inspection.triangles.formatted())
                    if let topology {
                        LabeledContent("Indexed boundary edges", value: topology.boundaryEdges.formatted())
                        LabeledContent("Non-manifold edges", value: topology.nonManifoldEdges.formatted())
                    }
                    LabeledContent(
                        "Area",
                        value: String(
                            format: "%.3f %@", inspection.surfaceArea,
                            metricScale ? "m²" : "units²"))
                    LabeledContent(
                        "Dimensions",
                        value: String(
                            format: "%.2f × %.2f × %.2f %@",
                            inspection.bounds.size.x, inspection.bounds.size.y, inspection.bounds.size.z,
                            metricScale ? "m" : "units"))
                }
            }
        }
    }

    private func undo() {
        if let mesh, let restored = history.undo(current: mesh, coordinatesChanged: coordinatesChanged) {
            colourBefore = nil
            coordinatesChanged = history.restoredCoordinatesChanged
            replace(restored)
        }
    }

    private func redo() {
        if let mesh, let restored = history.redo(current: mesh, coordinatesChanged: coordinatesChanged) {
            colourBefore = nil
            coordinatesChanged = history.restoredCoordinatesChanged
            replace(restored)
        }
    }

    private func measure(_ point: SCNVector3) {
        if measurement.count == 2 { measurement = [] }
        measurement.append(point)
        updateMeasurement()
    }

    private func updateMeasurement() {
        guard let scene else { return }
        scene.rootNode.childNode(withName: "measurement", recursively: false)?.removeFromParentNode()
        guard toolActive, tab == .measurements else { return }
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
            let distance = simd_length(SIMD3<Float>(measurement[1]) - SIMD3<Float>(measurement[0]))
            let text = SCNText(
                string: String(
                    format: "%.3f %@", distance,
                    metricScale ? "m" : "units"), extrusionDepth: 0)
            text.font = UIFont.boldSystemFont(ofSize: 12)
            text.firstMaterial?.diffuse.contents = UIColor.systemYellow
            text.firstMaterial?.lightingModel = .constant
            text.firstMaterial?.readsFromDepthBuffer = false
            let label = SCNNode(geometry: text)
            let midpoint = (SIMD3<Float>(measurement[0]) + SIMD3<Float>(measurement[1])) / 2
            label.position = SCNVector3(midpoint.x, midpoint.y + Float(radius * 2), midpoint.z)
            let scale = Float(radius / 4)
            label.scale = SCNVector3(scale, scale, scale)
            let bounds = text.boundingBox
            label.pivot = SCNMatrix4MakeTranslation((bounds.max.x + bounds.min.x) / 2, 0, 0)
            label.constraints = [SCNBillboardConstraint()]
            label.renderingOrder = 101
            root.addChildNode(label)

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
        guard toolActive, tab == .crop else { return }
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
        guard toolActive, tab == .crop, let index = Int(name.replacingOccurrences(of: "crop-handle-", with: "")),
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

    private func editingScene(_ mesh: MobileMesh) throws -> SCNScene {
        let scene = try ReviewSceneFactory().make(review: saved.review, mesh: mesh, camerasVisible: false)
        if coordinatesChanged {
            scene.rootNode.childNode(withName: "review-cameras", recursively: false)?.removeFromParentNode()
            scene.rootNode.childNode(withName: "review-points", recursively: false)?.removeFromParentNode()
        }
        return scene
    }

    private func replace(_ value: MobileMesh) {
        measurement = []
        showingBefore = false
        mesh = value
        inspection = MobileMeshInspection(mesh: value)
        topology = MeshTopology(mesh: value)
        lower = .zero
        upper = SIMD3(repeating: 1)
        scene = try? editingScene(value)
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
                history.record(mesh, coordinatesChanged: coordinatesChanged)
                colourBefore = nil
                replace(cropped)
                error = nil
            } catch { self.error = error.localizedDescription }
        }
    }

    private func transform(scale: Double, yaw: Double) {
        guard let mesh else { return }
        do {
            let transformed = try MeshTransform.apply(mesh, scale: scale, yawDegrees: yaw)
            history.record(mesh, coordinatesChanged: coordinatesChanged)
            coordinatesChanged = true
            colourBefore = nil
            replace(transformed)
            scaleFactor = 1
            yawDegrees = 0
            error = nil
        } catch { self.error = error.localizedDescription }
    }

    private func keepLargestComponent() {
        guard let mesh else { return }
        busy = true
        Task {
            defer { busy = false }
            do {
                let cleaned = try await Task.detached { try MeshComponents.retainingLargest(mesh) }.value
                history.record(mesh, coordinatesChanged: coordinatesChanged)
                colourBefore = nil
                replace(cleaned)
                error = nil
            } catch { self.error = error.localizedDescription }
        }
    }

    private func applyColour() {
        guard let mesh else { return }
        do {
            let adjusted = try colour.apply(
                mesh, exposure: exposure, temperature: temperature, saturation: saturation, compact: compact)
            history.record(mesh, coordinatesChanged: coordinatesChanged)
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
            let result = try library.saveEditedModel(
                mesh, source: saved, textureMimeType: mime, coordinatesChanged: coordinatesChanged)
            exported = result
            error = nil
        } catch { self.error = error.localizedDescription }
    }
}
