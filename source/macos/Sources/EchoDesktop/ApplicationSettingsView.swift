import EchoMaps
import SwiftUI

struct ApplicationSettingsView: View {
    @ObservedObject var workspace: WorkspaceViewModel

    var body: some View {
        TabView {
            Form {
                Section("Processing") {
                    Picker(
                        "Results during processing",
                        selection: Binding(
                            get: { workspace.defaultOutputMode },
                            set: { workspace.setDefaultOutputMode($0) })
                    ) {
                        ForEach(ProcessingOutputMode.allCases) { mode in
                            Text(mode.title).tag(mode)
                        }
                    }
                    .accessibilityIdentifier("settings.processing.outputMode")
                    Text(
                        "Projects use this default when opened unless they have an override. Changes apply immediately to the open project, including a run in progress."
                    )
                    .font(.caption).foregroundStyle(.secondary)
                    Text(
                        "Live previews may slow processing. All modes keep resumable checkpoints and the same reconstruction quality."
                    )
                    .font(.caption).foregroundStyle(.secondary)
                }
            }
            .formStyle(.grouped)
            .tabItem { Label("Processing", systemImage: "gearshape.2") }

            MonitorSettingsView().tabItem { Label("Host", systemImage: "menubar.rectangle") }

            MapboxSettingsView().tabItem { Label("Maps", systemImage: "map") }

            AlphaFeaturesView()
                .tabItem { Label("Alpha features", systemImage: "flask") }
        }
        .frame(width: 560, height: 360)
    }
}
