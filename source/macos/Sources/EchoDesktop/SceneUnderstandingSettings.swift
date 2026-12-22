import SwiftUI

struct SceneUnderstandingSettings: View {
    @Binding var settings: ProcessingSettings

    var body: some View {
        Form {
            Section("Photo classification") {
                SemanticResolutionSettings(settings: $settings)
                ModelDependencyNotice(settings: settings)
                    .modifier(SettingsSearchTarget(targetID: "semanticModel"))
            }
            Section("Sky") {
                SkyDepthSettings(settings: $settings)
                SkyTextureSettings(settings: $settings)
            }
            Section("Vegetation") {
                VegetationMatchingSettings(settings: $settings)
                VegetationMeshSettings(settings: $settings)
                VegetationTextureSettings(settings: $settings)
            }
            Section("Rock") {
                CliffRecoverySettings(settings: $settings)
            }
        }
        .formStyle(.grouped)
    }
}
