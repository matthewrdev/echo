import EchoRendering
import SceneKit
import SwiftUI
import UniformTypeIdentifiers

struct SurfaceAnalysisPanel: View {
    let artifact: SCNNode
    let camera: SCNNode?
    let metric: Bool
    let origin: GeoPosition?
    let data: CameraInspectionData?
    let point: SCNVector3?
    let inspect: (String) -> Void
    let close: () -> Void
    @State private var kind = "Horizontal"
    @State private var level = 0.0
    @State private var interval = 1.0
    @State private var angle = 0.0
    @State private var lines: [MeshSection] = []
    @State private var message = ""
    @State private var revision = 0
    @State private var photos: [String] = []

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 10) {
                HStack {
                    Text("Surface analysis").font(.headline)
                    Spacer()
                    Button("Close", systemImage: "xmark", action: close).labelStyle(.iconOnly)
                }
                Text(metric ? "Local coordinates in metres" : "Model units · Y assumed up").foregroundStyle(.secondary)
                SurveyControls(artifact: artifact, origin: metric ? origin : nil, metric: metric)
                Divider()
                Picker("Section", selection: $kind) {
                    ForEach(["Horizontal", "Vertical", "Contours"], id: \.self) { Text($0) }
                }
                if kind == "Vertical" {
                    TextField("Angle from X toward Z (°)", value: $angle, format: .number)
                }
                TextField(kind == "Vertical" ? "Plane offset" : "Height", value: $level, format: .number)
                if kind == "Contours" {
                    TextField("Interval", value: $interval, format: .number)
                }
                Button("Calculate") { revision += 1 }
                if !message.isEmpty { Text(message).font(.caption) }
                if !lines.isEmpty {
                    MeshSectionPlot(lines: lines, normal: normal)
                    Button("Export XYZ segments…") {
                        save(.commaSeparatedText) { url in
                            try MeshSection.csv(lines).write(to: url, options: .atomic)
                        }
                    }
                }
                Divider()
                Button("Export orthographic PNG…") {
                    save(.png) { url in
                        try OrthographicImage().render(artifact: artifact, camera: camera).write(
                            to: url, options: .atomic)
                    }
                }
                Text("Fits the entire surface using the current viewing direction and appearance.").font(.caption)
                Divider()
                Text("Click the mesh to position the section and find visible photographs.")
                if let point {
                    Text(
                        [point.x, point.y, point.z].map { Double($0).formatted(.number.precision(.fractionLength(3))) }
                            .joined(
                                separator: ", ")
                    ).textSelection(.enabled)
                    if let data {
                        Text("\(photos.count) possible views · actual texture sources may differ").font(.caption)
                        ForEach(photos, id: \.self) { id in
                            Button(data.photos[id]?.name ?? id) { inspect(id) }.lineLimit(1)
                        }
                    }
                }
            }.padding(10)
        }.frame(width: 255)
            .onChange(of: point.map { [$0.x, $0.y, $0.z] }) {
                guard let point else { return }
                level = simd_dot(normal, SIMD3(point.x, point.y, point.z))
                if let data {
                    photos = RestorationCameraVisibility().cameras(at: point, data: data, artifact: artifact)
                }
            }
            .onChange(of: kind) { reset() }
            .onChange(of: level) { reset() }
            .onChange(of: interval) { reset() }
            .onChange(of: angle) { reset() }
            .task(id: revision) {
                guard revision > 0 else { return }
                lines = []
                message = "Calculating…"
                do {
                    guard let geometry = artifact.geometry, let reader = MeshSectionReader(geometry) else {
                        throw CLIError(message: "Unsupported triangle format.")
                    }
                    let result = try await reader.sections(
                        normal: normal, level: level, interval: kind == "Contours" ? interval : nil)
                    try Task.checkCancellation()
                    lines = result
                    message = "\(result.count.formatted()) line segments"
                } catch {
                    if !Task.isCancelled { message = error.localizedDescription }
                }
            }
    }

    private var normal: SIMD3<Double> {
        let radians = angle * .pi / 180
        return kind == "Vertical" ? SIMD3(cos(radians), 0, sin(radians)) : SIMD3(0, 1, 0)
    }

    private func reset() {
        revision = 0
        lines = []
        message = ""
    }

    private func save(_ type: UTType, write: (URL) throws -> Void) {
        let panel = NSSavePanel()
        panel.allowedContentTypes = [type]
        guard panel.runModal() == .OK, let url = panel.url else { return }
        do { try write(url) } catch { message = error.localizedDescription }
    }
}
