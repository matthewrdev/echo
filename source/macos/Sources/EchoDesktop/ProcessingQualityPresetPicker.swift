import SwiftUI

struct ProcessingQualityPresetPicker: View {
    @Binding var settings: ProcessingSettings
    @State private var showDetails = false

    private var selected: ProcessingQualityPreset? {
        ProcessingQualityPreset.allCases.first { $0.matches(settings) }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack {
                Text("Processing quality").font(.headline)
                Spacer()
                if selected == nil {
                    Text("Custom").font(.caption.weight(.semibold)).foregroundStyle(.secondary)
                }
            }
            HStack(spacing: 8) {
                ForEach(ProcessingQualityPreset.allCases) { preset in
                    Button {
                        settings = preset.applying(to: settings)
                    } label: {
                        VStack(spacing: 4) {
                            Text(preset.rawValue).font(.callout.weight(.semibold))
                            Text(budgetLabel(preset.configuration)).font(.caption)
                        }
                        .frame(maxWidth: .infinity).padding(.vertical, 8)
                        .background(
                            selected == preset ? Color.accentColor.opacity(0.15) : Color.secondary.opacity(0.06),
                            in: RoundedRectangle(cornerRadius: 7)
                        )
                        .overlay(
                            RoundedRectangle(cornerRadius: 7).strokeBorder(
                                selected == preset ? Color.accentColor : .clear)
                        )
                        .contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                    .help(preset.summary)
                    .accessibilityAddTraits(selected == preset ? [.isSelected] : [])
                    .accessibilityIdentifier("settings.quality.\(preset.rawValue.lowercased())")
                }
            }
            Text(
                selected?.summary
                    ?? "Your quality settings are customised. Choose a preset to replace its classification, depth, fusion, mesh and texture options."
            )
            .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            DisclosureGroup("Preset details", isExpanded: $showDetails) {
                VStack(alignment: .leading, spacing: 7) {
                    ForEach(ProcessingQualityPreset.allCases) { preset in
                        let config = preset.configuration
                        Text(
                            "\(preset.rawValue): \(config.depthWidth) px depth · Auto fusion, \(config.fusionDetailMultiplier.formatted())× detail · \(budgetLabel(config))"
                        )
                        .font(.caption)
                        Text(
                            "\(config.depthPlanes) depth hypotheses · \(config.depthRefinementSamples) refinement samples · \(config.depthNeighbours) neighbouring views"
                        )
                    }
                    Text(
                        "Depth is limited by source photo resolution. Auto fusion adapts to scene scale and available memory. Triangle budgets are targets; topology can limit simplification."
                    )
                    Text(
                        "Presets keep your alignment settings, crop, depth bounds, hardware budgets and colour edits. Only Detailed enables vegetation optimisation. All three disable measurement hulls."
                    )
                    if settings.processingKind == .lod {
                        Text(
                            "Scene graph presets set the whole-scene working mesh budget, recalculate level budgets and set texture resolution per tile."
                        )
                    }
                }.font(.caption).foregroundStyle(.secondary).padding(.top, 6)
            }.font(.caption)
        }
        .modifier(SettingsSearchTarget(targetID: "processingQualityPreset"))
    }

    private func budgetLabel(_ config: ProcessingQualityConfiguration) -> String {
        let triangles =
            config.faceLimit < 1_000_000 ? "\(config.faceLimit / 1000)k" : "\(config.faceLimit / 1_000_000)m"
        let texture = settings.processingKind == .lod ? config.lodTextureSize : config.textureSize
        return "\(triangles) triangles · \(texture / 1024)K \(settings.processingKind == .lod ? "tiles" : "texture")"
    }
}
