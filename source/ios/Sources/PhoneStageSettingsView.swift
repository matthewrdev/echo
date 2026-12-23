import EchoMobile
import SwiftUI

struct PhoneStageSettingsView: View {
    let stage: MobilePipelineStage
    @Binding var settings: PhoneProcessingSettings
    var body: some View {
        Form {
            if stage != .export {
                Section("Stage quality · \(settings.qualityName(stage: stage.rawValue))") {
                    ForEach(["Low", "Medium", "High", "Ultra"], id: \.self) { name in
                        Button {
                            settings.applyPreset(name, stage: stage.rawValue)
                        } label: {
                            HStack {
                                Text(name)
                                Spacer()
                                if settings.qualityName(stage: stage.rawValue) == name {
                                    Image(systemName: "checkmark")
                                }
                            }
                        }
                    }
                }
            }
            Section("Detailed settings") { controls }
        }.navigationTitle(stage.shortTitle)
    }

    @ViewBuilder private var controls: some View {
        switch stage {
        case .features:
            PhoneIntegerSetting(
                title: "Analysis size (px)", value: $settings.imageDimension, range: 640...1920, step: 160)
            PhoneIntegerSetting(
                title: "Features per photo", value: $settings.featureLimit, range: 500...4000, step: 500)
            Text("Scale-invariant features. Line detection is not included in the phone engine.").font(.caption)
                .foregroundStyle(.secondary)
        case .matching:
            Picker("Photo linking", selection: $settings.linkingMode) {
                ForEach(PhotoLinkingMode.allCases, id: \.self) { Text($0.rawValue).tag($0) }
            }
            if settings.linkingMode == .smart {
                Text(
                    "Smart looks across all capture dates for up to 8 overlapping views and 4 GPS neighbours per photo. It uses sequence when spatial data is unavailable."
                )
                .font(.caption).foregroundStyle(.secondary)
            }
            PhoneIntegerSetting(
                title: settings.linkingMode == .smart ? "Sequence fallback window" : "Following photos",
                value: $settings.pairWindow, range: 2...12
            ).disabled(
                settings.matchAllPairs)
            PhoneDecimalSetting(title: "Uniqueness ratio", value: $settings.matchRatioThreshold, range: 0.01...1)
            PhoneDecimalSetting(title: "Descriptor distance", value: $settings.matchDistanceThreshold, range: 0.01...4)
            Text("All pairs grows quadratically. Higher matching thresholds also accept more false matches.").font(
                .caption
            ).foregroundStyle(.secondary)
        case .alignment:
            PhoneIntegerSetting(title: "Bundle iterations", value: $settings.bundleIterations, range: 1...100)
            Text("Stops early on convergence. GPS establishes scale when enough reliable measurements are available.")
                .font(.caption).foregroundStyle(.secondary)
        case .depth:
            PhoneIntegerSetting(title: "Map size (px)", value: $settings.depthWidth, range: 160...640, step: 80)
            PhoneIntegerSetting(title: "Search planes", value: $settings.depthPlanes, range: 16...96, step: 16)
            PhoneIntegerSetting(title: "Refinement samples", value: $settings.depthRefinementSamples, range: 3...16)
            PhoneIntegerSetting(title: "Stereo neighbours", value: $settings.depthNeighbours, range: 1...8)
            Toggle("Automatic depth range", isOn: $settings.depthRangeAutomatic)
            if !settings.depthRangeAutomatic {
                PhoneDecimalSetting(title: "Near distance", value: $settings.depthNear, range: 0.01...10000)
                PhoneDecimalSetting(title: "Far distance", value: $settings.depthFar, range: 0.02...100000)
                Text("Far must exceed near. Distances are metres only when the reconstruction is GPS referenced.").font(
                    .caption
                ).foregroundStyle(.secondary)
            }
        case .cloud:
            PhoneIntegerSetting(title: "Neighbouring views", value: $settings.cloudNeighbours, range: 1...64)
            PhoneIntegerSetting(
                title: "Minimum supporting views", value: $settings.cloudMinimumSupport,
                range: 1...max(1, min(64, settings.cloudNeighbours)))
            PhoneDecimalSetting(
                title: "Relative depth tolerance", value: $settings.cloudDepthTolerance, range: 0.001...0.1)
            PhoneDecimalSetting(
                title: "Reprojection tolerance (px)", value: $settings.cloudReprojectionTolerancePixels, range: 0.1...10
            )
            PhoneDecimalSetting(
                title: "Minimum parallax (°)", value: $settings.cloudMinimumParallaxDegrees, range: 0...10)
        case .fusion:
            PhoneIntegerSetting(
                title: "Grid sample budget", value: $settings.fusionSamples, range: 100000...1_000_000, step: 100000)
            PhoneIntegerSetting(
                title: "Working memory (MB)", value: $settings.fusionMemoryBudgetMb, range: 64...512, step: 64)
            PhoneDecimalSetting(title: "Detail multiplier", value: $settings.fusionDetailMultiplier, range: 0.25...16)
            PhoneDecimalSetting(title: "Voxel size (0 = automatic)", value: $settings.fusionVoxelSize, range: 0...100)
            Toggle("Allow coarser resolution to fit", isOn: $settings.fusionAllowCoarserResolution)
            Text(
                "Explicit voxel spacing must be at least 0.025. The memory budget applies to fusion, not the entire app."
            ).font(.caption).foregroundStyle(.secondary)
        case .mesh:
            Picker(
                "Boundary trimming",
                selection: Binding(
                    get: { settings.meshBoundaryTrim ?? 0 },
                    set: { settings.meshBoundaryTrim = $0 }
                )
            ) {
                ForEach(BoundaryTrimMode.allCases, id: \.self) { mode in
                    Text(mode.title).tag(mode.mobileCode)
                }
            }
            if let mode = BoundaryTrimMode.allCases.first(where: { $0.mobileCode == (settings.meshBoundaryTrim ?? 0) })
            {
                Text(mode.explanation).font(.caption).foregroundStyle(.secondary)
            }
            Toggle("Complete surface gaps", isOn: $settings.meshCompleteSurface)
                .accessibilityIdentifier("mesh-complete-surface")
            PhoneIntegerSetting(title: "Triangle budget", value: $settings.faceLimit, range: 1000...250000, step: 5000)
            Text(
                "Completion infers surfaces between observed patches and checks them against the photos. Turn it off to retain only observed geometry. The saved polygon crops both."
            ).font(.caption).foregroundStyle(.secondary)
        case .texture:
            Picker("Atlas size", selection: $settings.textureSize) {
                ForEach([1024, 2048], id: \.self) { Text("\($0) px").tag($0) }
            }
            PhoneIntegerSetting(title: "JPEG quality", value: $settings.textureJpegQuality, range: 25...100)
            PhoneIntegerSetting(title: "Seam blend (px)", value: $settings.textureSeamBlendPixels, range: 0...16)
            PhoneDecimalSetting(title: "Colour enhancement", value: $settings.textureColourEnhancement, range: 0...1)
            PhoneIntegerSetting(
                title: "Faces per chart", value: $settings.textureChartFaces, range: 16...8192, step: 16)
            PhoneDecimalSetting(title: "Chart angle (°)", value: $settings.textureChartAngle, range: 10...80)
            PhoneIntegerSetting(title: "Gutter (px)", value: $settings.textureGutter, range: 1...16)
        case .export:
            LabeledContent("Format", value: "GLB 2.0")
            LabeledContent("Texture", value: "Embedded JPEG")
            LabeledContent("Integrity", value: "SHA-256 verified")
            Text("Geometry and image quality come from Mesh and Texture. Every export is saved as a separate run.")
                .font(.caption).foregroundStyle(.secondary)
        }
    }
}
