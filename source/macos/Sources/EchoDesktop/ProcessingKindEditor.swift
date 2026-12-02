import SwiftUI

struct ProcessingKindEditor: View {
    @Binding var settings: ProcessingSettings
    @AppStorage("echo.alpha.sceneGraph") private var sceneGraphEnabled = false

    var body: some View {
        GroupBox("Scene graph · Alpha") {
            VStack(alignment: .leading, spacing: 8) {
                Toggle("Build a scene graph", isOn: lodEnabled)
                    .disabled(!sceneGraphEnabled && settings.processingKind != .lod)
                    .toggleStyle(.checkbox)
                    .accessibilityIdentifier("processing.lod.enabled")
                if !sceneGraphEnabled {
                    Text("Enable Scene graph in Echo Settings → Alpha features to start new scene graph runs.")
                        .font(.caption).foregroundStyle(.secondary)
                }
                VStack(alignment: .leading, spacing: 8) {
                    Stepper("Subdivision depth: \(settings.lodDepth)", value: $settings.lodDepth, in: 1...4)
                    HStack {
                        Text("Working mesh triangle budget")
                        TextField(
                            "Working mesh triangle budget", value: $settings.workingMeshTriangleBudget,
                            format: .number.grouping(.never)
                        )
                        .labelsHidden().textFieldStyle(.roundedBorder).frame(width: 120)
                    }
                    ForEach(0...settings.lodDepth, id: \.self) { level in
                        HStack {
                            Text(
                                "Level \(level) total triangles\(level == 0 ? " (overview)" : level == settings.lodDepth ? " (finest)" : "")"
                            )
                            TextField(
                                "Level \(level) triangle budget", value: levelBudget(level),
                                format: .number.grouping(.never)
                            )
                            .labelsHidden().textFieldStyle(.roundedBorder).frame(width: 120)
                        }
                    }
                    Button("Recalculate level budgets") {
                        settings.recalculateLodTriangleBudgets()
                    }
                    .accessibilityIdentifier("processing.lod.recalculate")
                    Picker("Tile textures", selection: $settings.lodTextureSize) {
                        ForEach([1024, 2048, 4096], id: \.self) { Text("\($0) px").tag($0) }
                    }
                }
                .disabled(settings.processingKind != .lod || !sceneGraphEnabled)
                Text(
                    "Changing the working mesh budget recalculates every level. You can then adjust individual levels."
                )
                .font(.caption).foregroundStyle(.secondary)
                Text(
                    "Each level’s triangle budget is shared across the entire scene. Budgets must increase toward the finest level and stay within the working mesh budget. Subdivision divides that allowance between tiles; it does not multiply it."
                )
                .font(.caption).foregroundStyle(.secondary)
            }
            .frame(maxWidth: .infinity, alignment: .leading)
            .padding(8)
        }
    }

    private func levelBudget(_ level: Int) -> Binding<Int> {
        Binding(
            get: {
                let budgets = settings.effectiveLodTriangleBudgets
                return budgets.indices.contains(level) ? budgets[level] : settings.faceLimit
            },
            set: { value in
                var budgets = settings.effectiveLodTriangleBudgets
                guard budgets.indices.contains(level) else { return }
                budgets[level] = value
                settings.lodTriangleBudgets = budgets
            })
    }

    private var lodEnabled: Binding<Bool> {
        Binding(
            get: { settings.processingKind == .lod },
            set: { settings.processingKind = $0 ? .lod : .model })
    }
}
