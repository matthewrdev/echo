import AppKit
import SwiftUI

struct TerrainProcessingView: View {
    @ObservedObject var workspace: WorkspaceViewModel
    @ObservedObject var sources: TerrainSourceLibrary
    @State private var elevationID = ""
    @State private var imageryID = "esri-world"
    @State private var elevation = ""
    @State private var imagery = "https://services.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer"
    @State private var datum = ""
    @State private var bounds = TerrainBounds(west: 0, south: 0, east: 0, north: 0)
    @State private var applyHeightOffset = false
    @State private var heightOffset = 0.0
    @State private var seamTolerance = 5.0
    @State private var gridSize = 512
    @State private var textureSize = 2048
    @State private var showsCustomSource = false
    @State private var failure: String?
    @State private var output: URL?
    @State private var building = false

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                Text("Stitch the saved textured mesh into surrounding terrain.").font(.title3)
                Text("Creates a separate terrain model from the selected run. The original project mesh is preserved.")
                    .foregroundStyle(.secondary)
                if let run = workspace.geographicRun {
                    Text("Saved run: \(run.id.prefix(8))").font(.caption).monospaced()
                }
                if !workspace.projectCatalog.terrainLayers.isEmpty {
                    Menu("Use project terrain layer") {
                        ForEach(workspace.projectCatalog.terrainLayers) { layer in
                            Button(layer.name) {
                                elevation = layer.elevationSource
                                if let source = layer.imagerySource { imagery = source }
                                datum = layer.metadata["verticalDatum"] ?? ""
                            }
                        }
                    }
                }
                TerrainSourcePicker(kind: .elevation, library: sources, selected: $elevationID, input: $elevation) {
                    datum = $0?.verticalDatum ?? ""
                }
                TerrainSourcePicker(kind: .imagery, library: sources, selected: $imageryID, input: $imagery) { _ in }
                HStack {
                    Button("Add Custom Source…") { showsCustomSource = true }
                    if !sources.custom.isEmpty {
                        Menu("Remove Custom Source") {
                            ForEach(sources.custom) { source in
                                Button(source.name) {
                                    do { try sources.remove(source) } catch { failure = error.localizedDescription }
                                    if elevationID == source.id { elevationID = "" }
                                    if imageryID == source.id { imageryID = "" }
                                }
                            }
                        }
                    }
                    Spacer()
                }
                GroupBox("Terrain area") {
                    VStack(alignment: .leading, spacing: 8) {
                        HStack {
                            coordinate("West", value: $bounds.west)
                            coordinate("East", value: $bounds.east)
                        }
                        HStack {
                            coordinate("South", value: $bounds.south)
                            coordinate("North", value: $bounds.north)
                        }
                        Button("Centre on project") { centreOnProject() }
                        Text(
                            "Longitude and latitude in degrees. Include space around every side of the mesh; maximum span is 0.5°."
                        )
                        .font(.caption).foregroundStyle(.secondary)
                    }.padding(6)
                }
                Form {
                    TextField("Elevation vertical datum", text: $datum, prompt: Text("e.g. AHD, EGM96, NAVD88"))
                    Toggle("Apply a mesh height offset", isOn: $applyHeightOffset)
                    if applyHeightOffset {
                        TextField("Height offset (metres)", value: $heightOffset, format: .number)
                    }
                    TextField("Maximum seam error (metres)", value: $seamTolerance, format: .number)
                    Picker(selection: $gridSize) {
                        ForEach([256, 512, 1024, 2048], id: \.self) { Text("\($0) samples").tag($0) }
                    } label: {
                        ProcessingSettingLabel(
                            title: "Terrain grid",
                            warning: gridSize > 512
                                ? "Doubling the terrain grid width roughly quadruples elevation samples and mesh cells to stitch."
                                : nil)
                    }
                    Picker(selection: $textureSize) {
                        ForEach([1024, 2048, 4096, 8192], id: \.self) { Text("\($0) px").tag($0) }
                    } label: {
                        ProcessingSettingLabel(
                            title: "Terrain texture",
                            warning: textureSize > 2048
                                ? "Doubling texture width quadruples pixels to fetch, blend and encode. Remote imagery can also require more downloads."
                                : nil)
                    }
                }.formStyle(.columns)
                Text(
                    "Use the DEM’s actual vertical datum. A height offset is required when it differs from the mesh. Terrain processing requires GDAL."
                )
                .font(.caption).foregroundStyle(.secondary)
                if let failure { Text(failure).foregroundStyle(.red).textSelection(.enabled) }
                if let output {
                    Button("Show terrain model in Finder") { NSWorkspace.shared.activateFileViewerSelecting([output]) }
                }
                HStack {
                    if building { ProgressView("Downloading and stitching terrain…").controlSize(.small) }
                    Spacer()
                    Button("Stitch Terrain…") { build() }.disabled(!canBuild)
                }
            }.padding(20).disabled(building)
        }
        .sheet(isPresented: $showsCustomSource) { TerrainCustomSourceView(library: sources) }
        .onAppear { centreOnProject() }
    }

    private func coordinate(_ title: String, value: Binding<Double>) -> some View {
        TextField(title, value: value, format: .number.precision(.fractionLength(6)))
    }

    private var canBuild: Bool {
        let inputs =
            !elevation.isEmpty && !imagery.isEmpty && !datum.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
        let validSettings = bounds.isValid && seamTolerance.isFinite && seamTolerance > 0 && heightOffset.isFinite
        return inputs && validSettings && workspace.canStitchTerrain && !building
    }

    private func centreOnProject() {
        guard let origin = workspace.inspection?.reconstruction?.origin else { return }
        bounds = TerrainBounds(
            west: origin.longitude - 0.01, south: origin.latitude - 0.01,
            east: origin.longitude + 0.01, north: origin.latitude + 0.01)
    }

    private func build() {
        guard canBuild, let run = workspace.geographicRun else { return }
        let panel = NSSavePanel()
        panel.title = "Choose a New Terrain Output Folder"
        panel.nameFieldStringValue = "\(workspace.inspection?.project.name ?? "Project") Terrain"
        panel.directoryURL = URL(fileURLWithPath: workspace.root).deletingLastPathComponent()
        guard panel.runModal() == .OK, let destination = panel.url else { return }
        let credits = [elevationID, imageryID].compactMap { id in sources.sources.first { $0.id == id } }
            .map { "\($0.attribution) — \($0.informationURL)" }.joined(separator: "; ")
        let request = TerrainStitchRequest(
            elevation: elevation, imagery: imagery, verticalDatum: datum,
            walls: [
                TerrainWallRunInput(
                    project: workspace.root, run: run.id, heightOffsetMetres: applyHeightOffset ? heightOffset : nil,
                    name: workspace.inspection?.project.name ?? "Mesh")
            ],
            gridLongEdge: gridSize, terrainTextureSize: textureSize, maxSeamErrorMetres: seamTolerance,
            attribution: credits, bounds: bounds)
        failure = nil
        output = nil
        building = true
        Task {
            defer { building = false }
            do {
                try await workspace.stitchTerrain(request, output: destination)
                output = destination.appendingPathComponent("cliff.glb")
            } catch { failure = error.localizedDescription }
        }
    }
}
