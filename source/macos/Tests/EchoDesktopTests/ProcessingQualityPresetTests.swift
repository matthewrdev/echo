import AppKit
import SwiftUI
import XCTest

@testable import EchoDesktop

final class ProcessingQualityPresetTests: XCTestCase {
    func testNewProjectsUseBalancedAndPresetsControlClassification() {
        let defaults = ProcessingSettings()
        XCTAssertTrue(ProcessingQualityPreset.balanced.matches(defaults))
        XCTAssertFalse(defaults.optimiseVegetation)
        let presets = ProcessingQualityPreset.allCases
        var custom = defaults
        custom.semanticMode = .off
        custom.semanticResolutionDivisor = 1
        let applied = presets.map { $0.applying(to: custom) }
        XCTAssertEqual(applied.map(\.semanticMode), [.optimisedSky, .optimisedSky, .lightweight])
        XCTAssertEqual(applied.map(\.semanticResolutionDivisor), [4, 2, 2])
        XCTAssertEqual(applied.map(\.optimiseVegetation), [false, false, true])
        XCTAssertEqual(applied.map(\.usesOptimisedSky), [true, true, false])
        var recovery = defaults
        recovery.recoverCliffDepth = true
        XCTAssertFalse(recovery.usesOptimisedSky)
        var matching = defaults
        matching.excludeVegetationFromMatching = true
        XCTAssertFalse(matching.usesOptimisedSky)
        custom = defaults
        custom.semanticMode = .full
        XCTAssertFalse(ProcessingQualityPreset.balanced.matches(custom))
        custom = defaults
        custom.semanticResolutionDivisor = 4
        XCTAssertFalse(ProcessingQualityPreset.balanced.matches(custom))
    }

    func testFastUsesRequestedBudgetsAndSkipsExpensiveOptionalWork() {
        let settings = ProcessingQualityPreset.fast.applying(to: ProcessingSettings())
        XCTAssertEqual(settings.faceLimit, 200_000)
        XCTAssertEqual(settings.textureSize, 2048)
        XCTAssertEqual(settings.depthWidth, 1024)
        XCTAssertFalse(settings.textureJointSolve)
        XCTAssertFalse(settings.textureReuseIslands)
        XCTAssertFalse(settings.meshCompleteSurface)
        XCTAssertFalse(settings.optimiseVegetation)
        XCTAssertEqual(settings.vegetationTextureScale, 0.25)
    }

    func testPresetsIncreaseDetailWithinSupportedLimitsAndKeepFusionAutomatic() throws {
        let configurations = ProcessingQualityPreset.allCases.map(\.configuration)
        XCTAssertEqual(configurations.map(\.faceLimit), [200_000, 400_000, 500_000])
        XCTAssertEqual(configurations.map(\.textureSize), [2048, 4096, 8192])
        XCTAssertEqual(configurations.map(\.depthWidth), [1024, 2048, 4096])
        XCTAssertEqual(configurations.map(\.depthPlanes), [64, 96, 128])
        XCTAssertEqual(configurations.map(\.depthRefinementSamples), [5, 9, 13])
        XCTAssertEqual(configurations.map(\.depthNeighbours), [3, 3, 5])
        XCTAssertEqual(configurations.map(\.fusionDetailMultiplier), [0.25, 0.5, 1])
        for preset in ProcessingQualityPreset.allCases {
            let settings = preset.applying(to: ProcessingSettings())
            XCTAssertEqual(settings.fusionVoxelSize, 0)
            XCTAssertFalse(settings.meshCloseHull)
            XCTAssertEqual(settings.vegetationTextureScale, 0.25)
            let saved = try JSONDecoder().decode(ProcessingSettings.self, from: JSONEncoder().encode(settings))
            XCTAssertTrue(preset.matches(saved))
            XCTAssertEqual(ProcessingQualityPreset.allCases.filter { $0.matches(saved) }, [preset])
        }
    }

    func testApplyingPresetChangesOnlyItsQualityControls() throws {
        var original = ProcessingSettings()
        original.subjectDistanceMode = .manual
        original.subjectDistanceLimit = 75
        original.depthRangeAutomatic = false
        original.depthNear = 3
        original.depthFar = 90
        original.featureLimit = 4000
        original.guidedAlignmentPass = false
        original.processingMemoryBudgetMb = 8192
        original.fusionVoxelSize = 0.2
        let managed: Set<String> = [
            "semanticMode", "semanticResolutionDivisor", "depthWidth", "depthPlanes", "depthRefinementSamples",
            "depthNeighbours", "fusionVoxelSize",
            "fusionDetailMultiplier", "faceLimit", "textureSize", "lodTextureSize", "lodTriangleBudgets",
            "meshBoundaryTrim", "meshCompleteSurface", "meshCloseHull", "optimiseVegetation", "vegetationTextureScale",
            "textureJointSolve", "texturePackingDivisor", "textureReuseIslands",
        ]
        let before = try dictionary(original)
        for preset in ProcessingQualityPreset.allCases {
            let result = preset.applying(to: original)
            let after = try dictionary(result)
            for key in Set(before.keys).union(after.keys).subtracting(managed) {
                XCTAssertEqual(before[key], after[key], "\(preset.rawValue) changed \(key)")
            }
            XCTAssertEqual(result.subjectDistanceLimit, 75)
            XCTAssertEqual(result.fusionVoxelSize, 0)
            XCTAssertEqual(original.fusionVoxelSize, 0.2)
        }
    }

    func testManualQualityOverridesBecomeCustomAndReapplyingRestoresPreset() {
        let preset = ProcessingQualityPreset.balanced
        var settings = preset.applying(to: ProcessingSettings())
        settings.faceLimit = 750_000
        XCTAssertFalse(ProcessingQualityPreset.allCases.contains { $0.matches(settings) })
        settings = preset.applying(to: settings)
        XCTAssertTrue(preset.matches(settings))
        settings.textureJointSolve = true
        XCTAssertFalse(preset.matches(settings))
    }

    func testSceneGraphsKeepModeAndDepthButRecalculateBudgetsAndTileResolution() {
        var settings = ProcessingSettings()
        settings.processingKind = .lod
        settings.lodDepth = 3
        settings.lodTriangleBudgets = [100, 1000, 10_000, 100_000]
        let fast = ProcessingQualityPreset.fast.applying(to: settings)
        XCTAssertEqual(fast.processingKind, .lod)
        XCTAssertEqual(fast.lodDepth, 3)
        XCTAssertEqual(fast.meshBoundaryTrim, settings.meshBoundaryTrim)
        XCTAssertTrue(ProcessingQualityPreset.fast.matches(fast))
        XCTAssertNil(fast.lodTriangleBudgets)
        XCTAssertEqual(fast.effectiveLodTriangleBudgets.last, 200_000)
        XCTAssertEqual(fast.lodTextureSize, 1024)
        var custom = fast
        custom.lodTriangleBudgets = [100, 1000, 10_000, 200_000]
        XCTAssertFalse(ProcessingQualityPreset.fast.matches(custom))
        XCTAssertNil(ProcessingQualityPreset.fast.applying(to: custom).lodTriangleBudgets)
    }

    func testSwitchingPresetsRetainsAlignmentAndReportsDepthInvalidation() {
        let fast = ProcessingQualityPreset.fast.applying(to: ProcessingSettings())
        let detailed = ProcessingQualityPreset.detailed.applying(to: fast)
        XCTAssertEqual(ProcessingImpact().firstChangedStage(from: fast, to: detailed), .depth)
        XCTAssertEqual(fast.featureWidth, detailed.featureWidth)
        XCTAssertEqual(fast.guidedAlignmentPass, detailed.guidedAlignmentPass)
    }

    func testPresetsCanBeFoundThroughSettingsSearch() {
        for term in ["Fast", "Balanced", "Detailed", "quality presets", "200k 2k", "400k 4k", "500k 8k"] {
            XCTAssertTrue(
                SettingsSearchIndex().search(term).contains {
                    $0.item.targetID == "processingQualityPreset" && $0.item.section == .quality
                }, term)
        }
    }

    @MainActor
    func testRenderPresetChoicesWhenRequested() async throws {
        try WindowedTests.requireOptIn()
        guard let path = ProcessInfo.processInfo.environment["ECHO_TEST_QUALITY_IMAGE"] else {
            throw XCTSkip("Set ECHO_TEST_QUALITY_IMAGE to inspect the native preset picker.")
        }
        let settings = ProcessingQualityPreset.fast.applying(to: ProcessingSettings())
        let host = NSHostingView(
            rootView:
                ProcessingQualityPresetPicker(settings: .constant(settings))
                .padding(24).frame(width: 760, height: 250)
                .environment(\.colorScheme, .light).background(Color.white))
        host.frame = NSRect(x: 0, y: 0, width: 760, height: 250)
        let window = NSWindow(contentRect: host.frame, styleMask: [.borderless], backing: .buffered, defer: false)
        window.contentView = host
        defer { window.contentView = nil }
        host.layoutSubtreeIfNeeded()
        try await Task.sleep(for: .milliseconds(400))
        host.layoutSubtreeIfNeeded()
        let bitmap = try XCTUnwrap(host.bitmapImageRepForCachingDisplay(in: host.bounds))
        host.cacheDisplay(in: host.bounds, to: bitmap)
        try XCTUnwrap(bitmap.representation(using: .png, properties: [:])).write(to: URL(fileURLWithPath: path))
    }

    private func dictionary(_ settings: ProcessingSettings) throws -> [String: NSObject] {
        try XCTUnwrap(JSONSerialization.jsonObject(with: JSONEncoder().encode(settings)) as? [String: NSObject])
    }
}
