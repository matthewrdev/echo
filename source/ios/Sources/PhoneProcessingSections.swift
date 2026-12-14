import EchoMobile
import SwiftUI

struct PhoneProcessingSections: View {
    @Binding var settings: PhoneProcessingSettings
    @Binding var finalRefinement: Bool

    var body: some View {
        Group {
            DisclosureGroup {
                Picker("Processing", selection: $finalRefinement) {
                    Text("Incremental").tag(false)
                    Text("Final refinement").tag(true)
                }.pickerStyle(.segmented).accessibilityIdentifier("processing-incremental-mode")
                Picker("Positioning", selection: $settings.localReconstruction) {
                    Text("Geographic").tag(false)
                    Text("Local").tag(true)
                }.pickerStyle(.segmented).accessibilityIdentifier("reconstruction-positioning")
                Text(
                    settings.localReconstruction
                        ? "Local ignores GPS for scale and placement. Distances are in model units and GPS cropping is off."
                        : "Geographic uses photo GPS to place the model on the map and scale it in metres when the positions agree."
                ).font(.footnote).foregroundStyle(.secondary)
            } label: {
                LabeledContent("Reconstruction", value: finalRefinement ? "Final refinement" : "Incremental")
            }
            DisclosureGroup("Per-stage settings") {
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
            DisclosureGroup("Run limits") {
                Stepper("Photo limit: \(settings.photoLimit)", value: $settings.photoLimit, in: 10...200, step: 10)
                Picker("Time limit", selection: $settings.maximumSeconds) {
                    ForEach([300, 600, 900, 1200, 1800], id: \.self) { Text("\($0 / 60) minutes").tag($0) }
                }
                LabeledContent("Fusion memory", value: "\(settings.fusionMemoryBudgetMb) MB")
            }
        }
    }
}
