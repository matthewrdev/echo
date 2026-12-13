import EchoMobile
import SwiftUI

struct PhoneProcessingSections: View {
    @Binding var settings: PhoneProcessingSettings
    var includesQuality = true
    var body: some View {
        Group {
            if includesQuality { PhoneQualitySection(settings: $settings) }
            Section("Reconstruction mode") {
                Picker("Positioning", selection: $settings.localReconstruction) {
                    Text("Geographic").tag(false)
                    Text("Local").tag(true)
                }.pickerStyle(.segmented).accessibilityIdentifier("reconstruction-positioning")
                Text(
                    settings.localReconstruction
                        ? "Smart linking can use GPS to find overlapping photos. Image geometry determines the local model. Scale is arbitrary and GPS polygons are unavailable."
                        : "Use GPS to reference the reconstruction and apply map polygons."
                )
                .font(.caption).foregroundStyle(.secondary)
                Button("Quick model") { settings.applyQuickModel() }
                    .accessibilityIdentifier("quick-model-preset")
                Text(
                    "Keeps detailed feature matching while limiting depth to 320 px, the mesh to 50,000 triangles and texture to 1K. Keeps your photo budget."
                )
                .font(.caption).foregroundStyle(.secondary)
            }
            Section("Per-stage settings") {
                ForEach(MobilePipelineStage.allCases) { stage in
                    NavigationLink {
                        PhoneStageSettingsView(stage: stage, settings: $settings)
                    } label: {
                        HStack {
                            Label(stage.shortTitle, systemImage: stage.symbol)
                            Spacer()
                            Text(stage == .export ? "GLB" : settings.qualityName(stage: stage.rawValue))
                                .foregroundStyle(.secondary).font(.caption)
                        }
                    }
                }
            }
            Section("Capture & run budget") {
                Stepper("Photo limit: \(settings.photoLimit)", value: $settings.photoLimit, in: 10...200, step: 10)
                Picker("Time limit", selection: $settings.maximumSeconds) {
                    ForEach([300, 600, 900, 1200, 1800], id: \.self) { Text("\($0 / 60) minutes").tag($0) }
                }
                Text(
                    "Global presets set a photo budget. Per-stage overrides keep the same input selection. You can edit the budget or refine the selected photos."
                ).font(.caption).foregroundStyle(.secondary)
            }
        }
    }
}
