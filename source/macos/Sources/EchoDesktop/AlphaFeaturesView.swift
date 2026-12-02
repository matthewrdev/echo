import SwiftUI

struct AlphaFeaturesView: View {
    @AppStorage("echo.alpha.sceneGraph") private var sceneGraphEnabled = false

    var body: some View {
        Form {
            Section("Alpha features") {
                Toggle("Scene graph", isOn: $sceneGraphEnabled)
                    .accessibilityIdentifier("settings.alpha.sceneGraph")
                Text(
                    "Build a tiled hierarchy with independent geometry and textures at each level. This experimental workflow can take substantially longer than a model run. Existing saved hierarchies remain viewable when disabled."
                )
                .font(.caption).foregroundStyle(.secondary)
            }
        }
        .formStyle(.grouped)
        .frame(width: 460, height: 220)
    }
}
