import EchoRendering
import SceneKit
import SwiftUI
import UniformTypeIdentifiers

struct SurveyControls: View {
    let artifact: SCNNode
    let origin: GeoPosition?
    let metric: Bool
    @State private var date = Date()
    @State private var tolerance = 0.1
    @State private var reference: URL?
    @State private var taskID: UUID?
    @State private var original: SCNGeometry?
    @State private var overlay: SCNGeometry?
    @State private var summary = ""
    @State private var working = false

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            if let origin {
                DisclosureGroup("Sun and shade") {
                    DatePicker("Time", selection: $date).labelsHidden().accessibilityLabel("Simulation date and time")
                    Text("Mac time · \(TimeZone.current.identifier)").font(.caption)
                    let sun = SunDirection.vector(at: date, origin: origin)
                    Text(
                        "Sun elevation \((asin(sun.y)*180/Double.pi).formatted(.number.precision(.fractionLength(1))))°"
                    )
                    Button("Simulate direct sunlight") {
                        reference = nil
                        taskID = UUID()
                    }.disabled(working)
                    Text("Uses face centres and outward normals. Only the loaded mesh casts shadows.").font(.caption)
                }
            } else {
                Text("Sun simulation requires a georeferenced run.").font(.caption)
            }
            DisclosureGroup("Compare with saved GLB") {
                TextField(metric ? "Tolerance (m)" : "Tolerance (units)", value: $tolerance, format: .number)
                Button("Choose reference model…") {
                    let panel = NSOpenPanel()
                    panel.allowedContentTypes = [UTType(filenameExtension: "glb") ?? .data]
                    guard panel.runModal() == .OK, let url = panel.url else { return }
                    reference = url
                    taskID = UUID()
                }.disabled(working || !tolerance.isFinite || tolerance <= 0)
                Text(
                    "Use an Echo GLB in the same coordinate frame. Each current face centre is tested against the reference surface. Missing coverage and misalignment can appear as change."
                ).font(.caption)
            }
            if working { ProgressView("Analysing surface…").controlSize(.small) }
            if !summary.isEmpty { Text(summary).font(.caption).textSelection(.enabled) }
            if working || overlay != nil { Button(working ? "Cancel analysis" : "Restore appearance") { clear() } }
        }
        .task(id: taskID) {
            guard taskID != nil else { return }
            restore()
            working = true
            summary = ""
            let sun = reference == nil ? origin.map { SunDirection.vector(at: date, origin: $0) } : nil
            let threshold = tolerance
            let timestamp = date.formatted()
            do {
                guard let geometry = artifact.geometry, let reader = MeshSectionReader(geometry) else {
                    throw CLIError(message: "Unsupported mesh geometry.")
                }
                let result = try await SurveyOverlay.calculate(
                    reader, sun: sun, reference: reference, tolerance: threshold)
                try Task.checkCancellation()
                guard artifact.geometry === geometry else {
                    working = false
                    return
                }
                original = geometry
                overlay = result.geometry
                artifact.geometry = result.geometry
                let percent = result.fraction.formatted(.percent.precision(.fractionLength(1)))
                if let reference {
                    summary =
                        "\(reference.lastPathComponent) · \(percent) of area exceeds \(threshold.formatted()) \(metric ? "m" : "units") in red. Teal is within tolerance."
                } else {
                    summary = "\(timestamp) · \(percent) of area in direct sun (gold). Blue indicates shade."
                }
            } catch {
                if Task.isCancelled { return }
                summary = error.localizedDescription
            }
            working = false
        }
        .onDisappear { clear() }
    }

    private func clear() {
        taskID = nil
        working = false
        summary = ""
        restore()
    }

    private func restore() {
        if let original, artifact.geometry === overlay { artifact.geometry = original }
        original = nil
        overlay = nil
    }
}
