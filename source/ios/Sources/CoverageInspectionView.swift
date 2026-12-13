import Charts
import EchoMaps
import EchoMobile
import SceneKit
import SwiftUI

struct CoverageInspectionView: View {
    let saved: SavedDesktopReview
    var stage: MobilePipelineStage? = nil
    @State private var evidenceReview: DesktopReview?
    @State private var coverage: SpatialCoverage?
    @State private var scene: SCNScene?
    @State private var error: String?
    @State private var map = false
    @State private var strength = false
    @State private var selectedBand: Int?
    @AppStorage("echo.mobile.mapStyle") private var mapStyle = MobileMapStyle.terrain
    private let names = ["Empty", "Low", "Medium", "High", "Peak"]
    private let colours: [Color] = [.gray, .red, .orange, .yellow, .green]
    private let hex = ["#888888", "#ef5350", "#ff9800", "#fdd835", "#43a047"]

    var body: some View {
        VStack(spacing: 8) {
            Picker("Coverage display", selection: $strength) {
                Text("Ground coverage").tag(false)
                Text("Point cloud").tag(true)
            }.pickerStyle(.segmented).padding(.horizontal)
            if strength, let evidenceReview {
                CoverageEvidenceView(
                    review: evidenceReview,
                    modelURL: stage == .mesh
                        ? StageArtifactView.path(.mesh, in: saved)
                        : stage == nil && FileManager.default.fileExists(atPath: saved.modelURL.path)
                            ? saved.modelURL : nil,
                    viewport: { scene, controls in
                        AnyView(ReviewViewport(scene: scene, onSelect: { _ in }, additionalControls: controls))
                    })
            } else if let coverage {
                if saved.review.origin != nil, saved.review.georeferenced {
                    Picker("Coverage view", selection: $map) {
                        Text("3D").tag(false)
                        Text("Map").tag(true)
                    }.pickerStyle(.segmented).padding(.horizontal)
                }
                if map, let origin = saved.review.origin {
                    let transform = MobileGeographicTransform(origin: origin)
                    MapboxMap(
                        scene: MapScene(
                            identity: saved.id + "-coverage", style: mapStyle.style,
                            shapes: coverage.cells.map { cell in
                                let band = SpatialCoverage.band(cell.value, maximum: coverage.maximum)
                                let corners = [
                                    [cell.minimumX, coverage.minimumY, cell.minimumZ],
                                    [cell.minimumX + cell.sizeX, coverage.minimumY, cell.minimumZ],
                                    [cell.minimumX + cell.sizeX, coverage.minimumY, cell.minimumZ + cell.sizeZ],
                                    [cell.minimumX, coverage.minimumY, cell.minimumZ + cell.sizeZ],
                                ]
                                return MapShape(
                                    coordinates: corners.map { point in
                                        let position = transform.geographic(point)
                                        return MapCoordinate(latitude: position.latitude, longitude: position.longitude)
                                    }, color: hex[band],
                                    opacity: selectedBand == nil || selectedBand == band ? 0.6 : 0.05)
                            }, fitMaxZoom: 22)
                    )
                    .overlay(alignment: .bottomTrailing) {
                        MapStyleButton(style: $mapStyle).padding(12).padding(.bottom, 30)
                    }
                } else if let scene {
                    ReviewViewport(scene: scene, onSelect: { _ in })
                }
                Chart(0..<5, id: \.self) { band in
                    BarMark(x: .value("Coverage", names[band]), y: .value("Cells", coverage.histogram[band]))
                        .foregroundStyle(colours[band])
                }.frame(height: 120).padding(.horizontal)
                HStack {
                    Button("All") { selectedBand = nil }
                    ForEach(0..<5, id: \.self) { band in
                        Button(names[band]) { selectedBand = selectedBand == band ? nil : band }
                            .tint(colours[band])
                    }
                }.font(.caption).buttonStyle(.bordered)
                Text(
                    coverage.isSurface
                        ? "Triangle-centre area per ground cell · \(coverage.sampleCount) triangles"
                        : "Samples per ground cell · \(coverage.sampleCount) saved points"
                )
                .font(.caption)

            } else if let error {
                ContentUnavailableView("Coverage unavailable", systemImage: "square.grid.3x3", description: Text(error))
            } else {
                ProgressView("Calculating coverage…")
            }
        }
        .navigationTitle("Coverage").navigationBarTitleDisplayMode(.inline)
        .toolbar {
            NavigationLink {
                PhotoSupportView(saved: saved)
            } label: {
                Label("Photo support", systemImage: "camera.viewfinder")
            }
        }
        .onChange(of: selectedBand) { _, _ in updateVisibility() }
        .task {
            do {
                let saved = saved
                let stage = stage
                let stagePath = stage.map { StageArtifactView.path($0, in: saved) }
                let result = try await Task.detached {
                    var review = saved.review
                    if let stage, [.cloud, .fusion].contains(stage) {
                        review = try JSONDecoder().decode(DesktopReview.self, from: Data(contentsOf: stagePath!))
                    }
                    let url = stage == .mesh ? stagePath! : saved.modelURL
                    let useMesh = stage == .mesh || stage == nil && FileManager.default.fileExists(atPath: url.path)
                    let mesh = useMesh ? try MobileMeshReader().read(url) : nil
                    return try CoverageInspectionData(
                        coverage: SpatialCoverage(points: review.points, mesh: mesh), review: review, mesh: mesh)
                }.value
                evidenceReview = result.review
                coverage = result.coverage
                scene = try makeScene(result)
            } catch { self.error = error.localizedDescription }
        }
    }

    private func makeScene(_ data: CoverageInspectionData) throws -> SCNScene {
        let coverage = data.coverage
        let scene = ReviewScene()
        let context = try ReviewSceneFactory().make(review: data.review, mesh: data.mesh, camerasVisible: false)
        for name in ["review-artifact", "review-points"] {
            if let node = context.rootNode.childNode(withName: name, recursively: false) {
                node.removeFromParentNode()
                node.name = "coverage-context"
                node.opacity = 0.2
                if name == "review-artifact" {
                    node.geometry?.firstMaterial?.fillMode = .lines
                    node.geometry?.firstMaterial?.diffuse.contents = UIColor.secondaryLabel
                }
                scene.rootNode.addChildNode(node)
            }
        }
        for cell in coverage.cells {
            let band = SpatialCoverage.band(cell.value, maximum: coverage.maximum)
            let box = SCNBox(
                width: cell.sizeX * 0.95, height: max(cell.sizeX, cell.sizeZ) * 0.04, length: cell.sizeZ * 0.95,
                chamferRadius: 0)
            box.firstMaterial?.diffuse.contents = UIColor(colours[band])
            box.firstMaterial?.lightingModel = .constant
            let node = SCNNode(geometry: box)
            node.name = "coverage-cell-\(band)"
            node.position = SCNVector3(
                cell.minimumX + cell.sizeX / 2, coverage.minimumY, cell.minimumZ + cell.sizeZ / 2)
            scene.rootNode.addChildNode(node)
        }
        let bounds = scene.rootNode.boundingBox
        let centre = (SIMD3<Float>(bounds.min) + SIMD3<Float>(bounds.max)) / 2
        let extent = max(0.001, simd_length(SIMD3<Float>(bounds.max) - SIMD3<Float>(bounds.min)))
        scene.framingRadius = Double(extent) / 2
        let target = SCNNode()
        target.name = "review-orbit-target"
        target.simdPosition = centre
        scene.rootNode.addChildNode(target)
        let camera = SCNNode()
        camera.name = "review-camera"
        camera.camera = SCNCamera()
        camera.camera?.zNear = Double(extent) / 10000
        camera.simdPosition = centre + SIMD3(extent * 0.3, extent, extent * 0.5)
        camera.look(at: SCNVector3(centre))
        scene.rootNode.addChildNode(camera)
        scene.background.contents = UIColor.secondarySystemBackground
        return scene
    }

    private func updateVisibility() {
        for node in scene?.rootNode.childNodes ?? [] where node.name?.hasPrefix("coverage-cell-") == true {
            node.opacity = selectedBand == nil || node.name == "coverage-cell-\(selectedBand!)" ? 1 : 0.08
        }
    }
}
