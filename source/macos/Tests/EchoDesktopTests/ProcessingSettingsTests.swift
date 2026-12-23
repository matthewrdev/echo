import XCTest

@testable import EchoDesktop

final class ProcessingSettingsTests: XCTestCase {
    func testBoundaryTrimModes() throws {
        let defaults = ProcessingSettings()
        XCTAssertEqual(defaults.meshBoundaryTrim, .guide)
        let legacy = try JSONDecoder().decode(ProcessingSettings.self, from: Data("{}".utf8))
        XCTAssertEqual(legacy.meshBoundaryTrim, .off)
        for preset in ProcessingQualityPreset.allCases {
            var settings = preset.applying(to: legacy)
            XCTAssertEqual(settings.meshBoundaryTrim, preset == .fast ? .balanced : .guide)
            XCTAssertTrue(preset.matches(settings))
            settings.meshBoundaryTrim = .off
            XCTAssertFalse(preset.matches(settings))
        }
        for mode in BoundaryTrimMode.allCases {
            var settings = defaults
            settings.meshBoundaryTrim = mode
            let data = try JSONEncoder().encode(settings)
            XCTAssertEqual(try JSONDecoder().decode(ProcessingSettings.self, from: data).meshBoundaryTrim, mode)
            if mode != defaults.meshBoundaryTrim {
                XCTAssertEqual(ProcessingImpact().firstChangedStage(from: defaults, to: settings), .mesh)
            }
        }
    }

    func testSemanticModes() throws {
        let decoder = JSONDecoder()
        let old = try decoder.decode(ProcessingSettings.self, from: Data("{}".utf8))
        XCTAssertEqual(old.semanticMode, .optimisedSky)
        for mode in SemanticMode.allCases {
            var settings = old
            settings.semanticMode = mode
            let data = try JSONEncoder().encode(settings)
            XCTAssertEqual(try decoder.decode(ProcessingSettings.self, from: data).semanticMode, mode)
            if mode != old.semanticMode {
                XCTAssertEqual(ProcessingImpact().firstChangedStage(from: old, to: settings), .depth)
            }
        }
        var matching = old
        matching.excludeVegetationFromMatching = true
        var changed = matching
        changed.semanticMode = .full
        XCTAssertEqual(ProcessingImpact().firstChangedStage(from: matching, to: changed), .matching)
        changed.semanticMode = .off
        XCTAssertFalse(changed.effectiveSemanticSettings.optimiseVegetation)
        XCTAssertNil(ProcessingImpact().firstChangedStage(from: changed.effectiveSemanticSettings, to: changed))
    }

    func testAdaptiveRefinementChangesSkyMaskWhenMaterialUseChanges() {
        for mode in [SemanticMode.lightweight, .hybrid, .optimisedSky] {
            var sky = ProcessingSettings()
            sky.semanticMode = mode
            sky.depthSuppressSky = true
            sky.recoverCliffDepth = false
            sky.excludeVegetationFromMatching = false
            sky.optimiseVegetation = false
            var materials = sky
            materials.optimiseVegetation = true
            XCTAssertTrue(mode.usesResolution)
            XCTAssertEqual(ProcessingImpact().firstChangedStage(from: sky, to: materials), .depth)
            XCTAssertEqual(ProcessingImpact().firstChangedStage(from: materials, to: sky), .depth)
        }
    }

    func testPhotoLinkingModes() throws {
        var settings = try JSONDecoder().decode(ProcessingSettings.self, from: Data("{}".utf8))
        XCTAssertEqual(settings.linkingMode, .smart)
        settings.linkingMode = .sequential
        let encoded = try JSONEncoder().encode(settings)
        XCTAssertEqual(try JSONDecoder().decode(ProcessingSettings.self, from: encoded).linkingMode, .sequential)
        settings.linkingMode = .exhaustive
        XCTAssertTrue(settings.matchAllPairs)
        settings.linkingMode = .smart
        XCTAssertEqual(settings.linkingMode, .smart)
    }

    func testViewSearchDistanceAutoAndCustomRoundTripAndInvalidateMatching() throws {
        let decoder = JSONDecoder()
        let defaults = try decoder.decode(ProcessingSettings.self, from: Data("{}".utf8))
        XCTAssertEqual(defaults.pairSearchDistance, 0)
        XCTAssertEqual(ProcessingSettings().pairSearchDistance, 0)
        for distance in [0.0, 200.0, 500.0] {
            let saved = try decoder.decode(
                ProcessingSettings.self, from: Data("{\"pairSearchDistance\":\(distance)}".utf8))
            let restored = try decoder.decode(ProcessingSettings.self, from: JSONEncoder().encode(saved))
            XCTAssertEqual(restored.pairSearchDistance, distance)
        }
        var custom = defaults
        custom.pairSearchDistance = 200
        XCTAssertEqual(ProcessingImpact().firstChangedStage(from: defaults, to: custom), .matching)
        XCTAssertEqual(ProcessingImpact().firstChangedStage(from: custom, to: defaults), .matching)
    }

    func testPackingResolutionRoundTripAndTextureInvalidation() throws {
        let original = try JSONDecoder().decode(ProcessingSettings.self, from: Data("{}".utf8))
        XCTAssertEqual(original.texturePackingDivisor, 0)
        for divisor in [1, 2, 4] {
            var changed = original
            changed.texturePackingDivisor = divisor
            let restored = try JSONDecoder().decode(ProcessingSettings.self, from: JSONEncoder().encode(changed))
            XCTAssertEqual(restored.texturePackingDivisor, divisor)
            XCTAssertEqual(ProcessingImpact().firstChangedStage(from: original, to: restored), .texture)
            XCTAssertEqual(restored.textureSize, original.textureSize)
        }
    }

    func testSemanticResolutionRoundTripAndInvalidatesClassification() throws {
        let saved = try JSONDecoder().decode(ProcessingSettings.self, from: Data("{}".utf8))
        XCTAssertEqual(saved.semanticResolutionDivisor, 2)
        for divisor in [0, 1, 4] {
            var changed = saved
            changed.semanticResolutionDivisor = divisor
            let restored = try JSONDecoder().decode(ProcessingSettings.self, from: JSONEncoder().encode(changed))
            XCTAssertEqual(restored.semanticResolutionDivisor, divisor)
            XCTAssertEqual(ProcessingImpact().firstChangedStage(from: saved, to: restored), .depth)
            var matching = restored
            matching.excludeVegetationFromMatching = true
            var previous = saved
            previous.excludeVegetationFromMatching = true
            XCTAssertEqual(ProcessingImpact().firstChangedStage(from: previous, to: matching), .matching)
        }
    }

    func testNewProjectsBudgetVegetationTextureAndPreserveSavedSettings() throws {
        let decoder = JSONDecoder()
        let defaults = try decoder.decode(ProcessingSettings.self, from: Data("{}".utf8))
        XCTAssertEqual(defaults.vegetationTextureScale, 0.25)
        XCTAssertFalse(defaults.optimiseVegetation)
        let saved = try decoder.decode(
            ProcessingSettings.self,
            from: Data(
                #"{"vegetationTextureScale":0.65,"texturePackingDivisor":0,"fusionIslandMode":"off","meshIslandMode":"off"}"#
                    .utf8))
        let restored = try decoder.decode(ProcessingSettings.self, from: JSONEncoder().encode(saved))
        XCTAssertEqual(restored.vegetationTextureScale, 0.65)
        XCTAssertEqual(restored.texturePackingDivisor, 0)
        XCTAssertEqual(restored.fusionIslandMode, .off)
        XCTAssertEqual(restored.meshIslandMode, .off)
    }

    func testIslandReuseDefaultsRoundTripAndInvalidateOnlyTexture() throws {
        let original = try JSONDecoder().decode(ProcessingSettings.self, from: Data("{}".utf8))
        XCTAssertFalse(original.textureReuseIslands)
        XCTAssertEqual(original.textureReuseColourTolerance, 3)
        XCTAssertEqual(original.textureReuseVariationTolerance, 6)
        var changed = original
        changed.textureReuseIslands = true
        changed.textureReuseColourTolerance = 8
        changed.textureReuseVariationTolerance = 12
        let restored = try JSONDecoder().decode(ProcessingSettings.self, from: JSONEncoder().encode(changed))
        XCTAssertTrue(restored.textureReuseIslands)
        XCTAssertEqual(restored.textureReuseColourTolerance, 8)
        XCTAssertEqual(restored.textureReuseVariationTolerance, 12)
        XCTAssertEqual(ProcessingImpact().firstChangedStage(from: original, to: restored), .texture)
        var toleranceOnly = original
        toleranceOnly.textureReuseVariationTolerance = 10
        XCTAssertEqual(ProcessingImpact().firstChangedStage(from: original, to: toleranceOnly), .texture)
    }

    func testLodDefaultsRoundTripAndProcessingImpact() throws {
        let original = try JSONDecoder().decode(ProcessingSettings.self, from: Data("{}".utf8))
        XCTAssertEqual(original.processingKind, .model)
        XCTAssertEqual(original.lodDepth, 2)
        XCTAssertEqual(original.lodTextureSize, 2048)
        var enabled = original
        enabled.processingKind = .lod
        let restored = try JSONDecoder().decode(ProcessingSettings.self, from: JSONEncoder().encode(enabled))
        XCTAssertEqual(restored.processingKind, .lod)
        XCTAssertEqual(ProcessingImpact().firstChangedStage(from: original, to: restored), .mesh)
        var depth = enabled
        depth.lodDepth = 3
        XCTAssertEqual(ProcessingImpact().firstChangedStage(from: enabled, to: depth), .mesh)
        var resolution = enabled
        resolution.lodTextureSize = 1024
        XCTAssertEqual(ProcessingImpact().firstChangedStage(from: enabled, to: resolution), .texture)
        XCTAssertEqual(ProcessingImpact().firstChangedStage(from: enabled, to: original), .mesh)
    }

    func testLodLevelBudgetsRoundTripAndInvalidateMesh() throws {
        var original = ProcessingSettings()
        original.processingKind = .lod
        XCTAssertEqual(original.effectiveLodTriangleBudgets, [25_000, 100_000, 400_000])
        var changed = original
        changed.lodTriangleBudgets = [200_000, 600_000, 1_500_000]
        let restored = try JSONDecoder().decode(ProcessingSettings.self, from: JSONEncoder().encode(changed))
        XCTAssertEqual(restored.effectiveLodTriangleBudgets, changed.effectiveLodTriangleBudgets)
        XCTAssertEqual(ProcessingImpact().firstChangedStage(from: original, to: restored), .mesh)
        changed.lodDepth = 3
        XCTAssertEqual(changed.effectiveLodTriangleBudgets, [200_000, 600_000, 1_500_000, 1_500_000])
    }

    func testWorkingMeshBudgetRecalculatesStoredLodLevels() throws {
        let saved = Data(
            #"{"processingKind":"lod","faceLimit":500000,"lodDepth":3,"lodTriangleBudgets":[7812,31250,125000,500000]}"#
                .utf8)
        var settings = try JSONDecoder().decode(ProcessingSettings.self, from: saved)
        XCTAssertEqual(settings.effectiveLodTriangleBudgets, [7_812, 31_250, 125_000, 500_000])

        settings.workingMeshTriangleBudget = 20_500_000

        XCTAssertEqual(settings.faceLimit, 20_500_000)
        XCTAssertNil(settings.lodTriangleBudgets)
        XCTAssertEqual(settings.effectiveLodTriangleBudgets, [320_312, 1_281_250, 5_125_000, 20_500_000])
        let restored = try JSONDecoder().decode(ProcessingSettings.self, from: JSONEncoder().encode(settings))
        XCTAssertEqual(restored.effectiveLodTriangleBudgets, settings.effectiveLodTriangleBudgets)

        settings.lodTriangleBudgets = [100_000, 500_000, 2_000_000, 10_000_000]
        settings.workingMeshTriangleBudget = 500_000
        XCTAssertEqual(settings.effectiveLodTriangleBudgets, [7_812, 31_250, 125_000, 500_000])
    }

    func testRecalculateLodBudgetsRestoresAutomaticLevelsAtCurrentDepth() throws {
        var settings = ProcessingSettings()
        settings.lodTriangleBudgets = [200_000, 600_000, 1_500_000]
        settings.lodDepth = 3

        settings.recalculateLodTriangleBudgets()

        XCTAssertEqual(settings.faceLimit, 400_000)
        XCTAssertEqual(settings.effectiveLodTriangleBudgets, [6_250, 25_000, 100_000, 400_000])
        let restored = try JSONDecoder().decode(ProcessingSettings.self, from: JSONEncoder().encode(settings))
        XCTAssertNil(restored.lodTriangleBudgets)
        XCTAssertEqual(restored.effectiveLodTriangleBudgets, settings.effectiveLodTriangleBudgets)
    }

    func testUnchangedWorkingMeshBudgetPreservesManualLevels() {
        var settings = ProcessingSettings()
        settings.lodTriangleBudgets = [200_000, 600_000, 1_500_000]

        settings.workingMeshTriangleBudget = 400_000

        XCTAssertEqual(settings.lodTriangleBudgets, [200_000, 600_000, 1_500_000])
    }

    func testDefaultsMatchReviewedScanQualitySettings() throws {
        let repository = URL(fileURLWithPath: #filePath).deletingLastPathComponent().deletingLastPathComponent()
            .deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
        let defaults = try XCTUnwrap(
            JSONSerialization.jsonObject(with: JSONEncoder().encode(ProcessingSettings())) as? [String: Any])
        let decoded = try JSONDecoder().decode(ProcessingSettings.self, from: Data("{}".utf8))
        let missing = try XCTUnwrap(
            JSONSerialization.jsonObject(with: JSONEncoder().encode(decoded)) as? [String: Any])
        var legacyDefaults = defaults
        legacyDefaults["meshBoundaryTrim"] = "off"
        XCTAssertEqual(missing as NSDictionary, legacyDefaults as NSDictionary)
        let fields = [
            "depthSuppressSky", "textureSuppressSky", "optimiseVegetation", "recoverCliffDepth",
            "bundleIterations", "gpsPairNeighbours", "frustumPairNeighbours",
            "featureWidth", "featureLimit", "depthPlanes", "depthRefinementSamples", "depthNeighbours",
            "depthRangeAutomatic",
            "subjectDistanceMode", "cloudNeighbours", "cloudMinimumSupport", "cloudDepthTolerance",
            "cloudReprojectionTolerancePixels", "cloudMinimumParallaxDegrees", "fusionIslandMode",
            "faceLimit", "meshCompleteSurface", "meshIslandMode", "textureSize",
        ]
        for name in ["can-lolo", "northern-buttress", "je-taime"] {
            let file = repository.appendingPathComponent("tests/Echo.Tests/Fixtures/reconstruction/\(name).json")
            let fixture = try XCTUnwrap(JSONSerialization.jsonObject(with: Data(contentsOf: file)) as? [String: Any])
            let reviewed = try XCTUnwrap(fixture["settings"] as? [String: Any])
            for field in fields {
                if !["optimiseVegetation", "faceLimit", "textureSize"].contains(field) {
                    XCTAssertEqual(defaults[field] as? NSObject, reviewed[field] as? NSObject, "\(name): \(field)")
                }
            }
        }
    }

    func testBalancedDefaultsPreserveSavedResolutions() throws {
        XCTAssertEqual(ProcessingSettings().featureWidth, 2000)
        XCTAssertEqual(ProcessingSettings().featureLimit, 6000)
        XCTAssertEqual(ProcessingSettings().depthWidth, 2048)
        let decoder = JSONDecoder()
        XCTAssertEqual(try decoder.decode(ProcessingSettings.self, from: Data("{}".utf8)).depthWidth, 2048)
        XCTAssertEqual(
            try decoder.decode(ProcessingSettings.self, from: Data("{\"depthWidth\":1024}".utf8)).depthWidth, 1024)
    }

    func testSavedHigherBudgetsSurviveDecoding() throws {
        let data = Data(
            """
            {"featureWidth":2560,"featureLimit":8000,"depthWidth":2560,"depthPlanes":128,
             "depthRefinementSamples":13,"depthNeighbours":4,"fusionDetailMultiplier":1,"faceLimit":500000}
            """.utf8)
        let saved = try JSONDecoder().decode(ProcessingSettings.self, from: data)
        XCTAssertEqual(saved.featureWidth, 2560)
        XCTAssertEqual(saved.featureLimit, 8000)
        XCTAssertEqual(saved.depthWidth, 2560)
        XCTAssertEqual(saved.depthPlanes, 128)
        XCTAssertEqual(saved.depthRefinementSamples, 13)
        XCTAssertEqual(saved.depthNeighbours, 4)
        XCTAssertEqual(saved.fusionDetailMultiplier, 1)
        XCTAssertEqual(saved.faceLimit, 500_000)
    }

    func testHullClosureRoundTripAndMeshOnlyImpact() throws {
        let original = try JSONDecoder().decode(ProcessingSettings.self, from: Data("{}".utf8))
        XCTAssertFalse(ProcessingSettings().meshCloseHull)
        XCTAssertFalse(original.meshCloseHull)
        var changed = original
        changed.meshCloseHull = true
        XCTAssertEqual(ProcessingImpact().firstChangedStage(from: original, to: changed), .mesh)
        let restored = try JSONDecoder().decode(ProcessingSettings.self, from: JSONEncoder().encode(changed))
        XCTAssertTrue(restored.meshCloseHull)
    }

    func testSubjectDistanceDefaultsRoundTripAndDepthImpact() throws {
        let original = try JSONDecoder().decode(ProcessingSettings.self, from: Data("{}".utf8))
        XCTAssertEqual(original.subjectDistanceMode, .auto)
        XCTAssertEqual(original.subjectDistanceLimit, 200)
        for mode in SubjectDistanceMode.allCases {
            var changed = original
            changed.subjectDistanceMode = mode
            changed.subjectDistanceLimit = 125
            let restored = try JSONDecoder().decode(
                ProcessingSettings.self, from: JSONEncoder().encode(changed))
            XCTAssertEqual(restored.subjectDistanceMode, mode)
            XCTAssertEqual(restored.subjectDistanceLimit, 125)
            XCTAssertEqual(ProcessingImpact().firstChangedStage(from: original, to: changed), .depth)
        }
        XCTAssertThrowsError(
            try JSONDecoder().decode(
                ProcessingSettings.self, from: Data("{\"subjectDistanceMode\":\"unknown\"}".utf8)))
    }

    func testColourFinishRoundTripAndTextureOnlyImpact() throws {
        let original = try JSONDecoder().decode(ProcessingSettings.self, from: Data("{}".utf8))
        XCTAssertEqual(original.textureColourEnhancement, 0.5)
        XCTAssertEqual(original.textureSeamBlendPixels, 4)
        var changed = original
        changed.textureColourEnhancement = 0.7
        changed.textureSeamBlendPixels = 8
        let restored = try JSONDecoder().decode(
            ProcessingSettings.self, from: JSONEncoder().encode(changed))
        XCTAssertEqual(restored.textureColourEnhancement, 0.7)
        XCTAssertEqual(restored.textureSeamBlendPixels, 8)
        XCTAssertEqual(ProcessingImpact().firstChangedStage(from: original, to: changed), .texture)
        changed.textureColourEnhancement = 0
        XCTAssertEqual(ProcessingImpact().firstChangedStage(from: original, to: changed), .texture)
    }

    func testResourceDefaultsAreAutomaticAndRetainExplicitLimits() throws {
        let automatic = try JSONDecoder().decode(ProcessingSettings.self, from: Data("{}".utf8))
        XCTAssertEqual(automatic.depthMemoryBudgetMb, 0)
        XCTAssertEqual(automatic.depthConcurrency, 0)
        XCTAssertEqual(automatic.processingMemoryBudgetMb, 0)
        let manual = try JSONDecoder().decode(
            ProcessingSettings.self,
            from: Data("{\"depthMemoryBudgetMb\":4096,\"depthConcurrency\":2}".utf8))
        XCTAssertEqual(manual.depthMemoryBudgetMb, 4096)
        XCTAssertEqual(manual.depthConcurrency, 2)
    }

    func testComputeBackendUsesTypedWireNamesAndInvalidatesFeatures() throws {
        let original = try JSONDecoder().decode(ProcessingSettings.self, from: Data("{}".utf8))
        XCTAssertEqual(original.computeBackend, .auto)
        for backend in ComputeBackend.allCases {
            var settings = original
            settings.computeBackend = backend
            let data = try JSONEncoder().encode(settings)
            let restored = try JSONDecoder().decode(ProcessingSettings.self, from: data)
            XCTAssertEqual(restored.computeBackend, backend)
            let json = try XCTUnwrap(JSONSerialization.jsonObject(with: data) as? [String: Any])
            XCTAssertEqual(json["computeBackend"] as? String, backend.rawValue)
            if backend != .auto {
                XCTAssertEqual(ProcessingImpact().firstChangedStage(from: original, to: settings), .features)
            }
        }
        for value in ["0", "42", "\"unknown\""] {
            let data = Data(("{\"computeBackend\":" + value + "}").utf8)
            XCTAssertThrowsError(try JSONDecoder().decode(ProcessingSettings.self, from: data))
        }
    }

    func testSkyDepthSettingDefaultsOnAndPreservesExplicitOptOut() throws {
        let original = try JSONDecoder().decode(ProcessingSettings.self, from: Data("{}".utf8))
        XCTAssertTrue(original.depthSuppressSky)
        XCTAssertTrue(ProcessingSettings().depthSuppressSky)
        var changed = original
        changed.depthSuppressSky = false
        XCTAssertEqual(ProcessingImpact().firstChangedStage(from: original, to: changed), .depth)
        let restored = try JSONDecoder().decode(ProcessingSettings.self, from: JSONEncoder().encode(changed))
        XCTAssertFalse(restored.depthSuppressSky)
    }

    func testFusionMemoryAndResolutionRoundTripAndInvalidateFusion() throws {
        let original = try JSONDecoder().decode(ProcessingSettings.self, from: Data("{}".utf8))
        XCTAssertEqual(original.fusionMemoryBudgetMb, 0)
        XCTAssertEqual(original.fusionVoxelSize, 0)
        XCTAssertFalse(original.fusionAllowCoarserResolution)
        var changed = original
        changed.fusionMemoryBudgetMb = 32_768
        XCTAssertEqual(ProcessingImpact().firstChangedStage(from: original, to: changed), .fusion)
        changed = original
        changed.fusionVoxelSize = 0.05
        XCTAssertEqual(ProcessingImpact().firstChangedStage(from: original, to: changed), .fusion)
        changed = original
        changed.fusionAllowCoarserResolution = true
        XCTAssertEqual(ProcessingImpact().firstChangedStage(from: original, to: changed), .fusion)
        changed.fusionMemoryBudgetMb = 32_768
        changed.fusionVoxelSize = 0.05
        let restored = try JSONDecoder().decode(ProcessingSettings.self, from: JSONEncoder().encode(changed))
        XCTAssertEqual(restored.fusionMemoryBudgetMb, 32_768)
        XCTAssertEqual(restored.fusionVoxelSize, 0.05)
        XCTAssertTrue(restored.fusionAllowCoarserResolution)
        XCTAssertTrue(restored.summary(for: .fusion).contains("32 GiB"))
        XCTAssertTrue(restored.summary(for: .fusion).contains("5 cm"))
    }

    func testSemanticSettingsInvalidateTheirConsumers() {
        let original = ProcessingQualityPreset.detailed.applying(to: ProcessingSettings())
        let impact = ProcessingImpact()
        var changed = original
        changed.recoverCliffDepth = true
        XCTAssertEqual(impact.firstChangedStage(from: original, to: changed), .depth)
        changed = original
        changed.optimiseVegetation = false
        XCTAssertEqual(impact.firstChangedStage(from: original, to: changed), .depth)
        var full = original
        full.semanticMode = .full
        changed.semanticMode = .full
        XCTAssertEqual(impact.firstChangedStage(from: full, to: changed), .mesh)
        changed = original
        changed.vegetationMeshToleranceMultiplier = 3
        XCTAssertEqual(impact.firstChangedStage(from: original, to: changed), .mesh)
        changed = original
        changed.vegetationTextureScale = 0.5
        XCTAssertEqual(impact.firstChangedStage(from: original, to: changed), .texture)
    }

    func testHoleClosureSettingsRoundTripAndInvalidateOnlyMesh() throws {
        let defaults = try JSONDecoder().decode(ProcessingSettings.self, from: Data("{}".utf8))
        XCTAssertTrue(defaults.meshCloseInteriorHoles)
        XCTAssertEqual(defaults.meshMaximumHoleRadius, 0)
        var changed = defaults
        changed.meshMaximumHoleRadius = 5.72
        XCTAssertEqual(ProcessingImpact().firstChangedStage(from: defaults, to: changed), .mesh)
        changed.meshCloseInteriorHoles = false
        let restored = try JSONDecoder().decode(ProcessingSettings.self, from: JSONEncoder().encode(changed))
        XCTAssertFalse(restored.meshCloseInteriorHoles)
        XCTAssertEqual(restored.meshMaximumHoleRadius, 5.72)
        changed = defaults
        changed.meshCloseInteriorHoles = false
        XCTAssertEqual(ProcessingImpact().firstChangedStage(from: defaults, to: changed), .mesh)
    }

    func testSurfaceCompletionCanBeDisabledWithoutInvalidatingFusion() throws {
        let original = try JSONDecoder().decode(ProcessingSettings.self, from: Data("{}".utf8))
        XCTAssertTrue(original.meshCompleteSurface)
        var changed = original
        changed.meshCompleteSurface = false
        XCTAssertEqual(ProcessingImpact().firstChangedStage(from: original, to: changed), .mesh)
        let restored = try JSONDecoder().decode(ProcessingSettings.self, from: JSONEncoder().encode(changed))
        XCTAssertFalse(restored.meshCompleteSurface)
        XCTAssertTrue(restored.summary(for: .mesh).contains("surface completion off"))
    }

    func testOlderProjectSettingsDecodeAndNewControlsRoundTrip() throws {
        let old = Data(#"{"featureWidth":800,"textureSize":4096}"#.utf8)
        var settings = try JSONDecoder().decode(ProcessingSettings.self, from: old)
        XCTAssertEqual(settings.featureWidth, 800)
        XCTAssertEqual(settings.cloudNeighbours, 16)
        XCTAssertEqual(settings.textureChartFaces, 512)
        XCTAssertEqual(settings.frustumPairNeighbours, 32)
        XCTAssertTrue(settings.scaleInvariantFeatures)
        XCTAssertTrue(settings.guidedAlignmentPass)
        XCTAssertTrue(settings.depthRangeAutomatic)
        XCTAssertEqual(settings.depthMemoryBudgetMb, 0)
        XCTAssertEqual(settings.depthBackend, "auto")
        XCTAssertEqual(settings.meshIslandMode, .main)
        XCTAssertEqual(ProcessingSettings().meshIslandMode, .main)
        XCTAssertEqual(settings.meshIslandMinimumAreaPercent, 0.1)
        XCTAssertFalse(settings.optimiseVegetation)
        XCTAssertFalse(settings.recoverCliffDepth)
        settings.optimiseVegetation = true
        settings.recoverCliffDepth = true
        settings.vegetationMeshToleranceMultiplier = 3
        settings.vegetationTextureScale = 0.5
        settings.depthBackend = "metal-validated"
        settings.depthRangeAutomatic = false
        settings.depthNear = 5
        settings.depthFar = 6000
        settings.scaleInvariantFeatures = false
        settings.guidedAlignmentPass = false
        settings.frustumPairNeighbours = 24
        settings.pairSearchDistance = 350
        settings.detectLines = false
        settings.lineLimit = 1200
        settings.lineMinimumLength = 40
        settings.lineGradientThreshold = 0.04
        settings.lineSplitRegions = false
        settings.depthConcurrency = 4
        settings.depthWorkerThreads = 12
        settings.cloudWorkerThreads = 4
        settings.cloudBatchRows = 16
        settings.cloudReprojectionTolerancePixels = 0.8
        settings.cloudMinimumParallaxDegrees = 1.2
        settings.depthMemoryBudgetMb = 2048
        settings.depthWidth = 4096
        settings.depthRefinementSamples = 32
        settings.depthNeighbours = 8
        settings.matchAllPairs = true
        settings.cloudMinimumSupport = 3
        settings.fusionDetailMultiplier = 2
        settings.textureJpegQuality = 99
        settings.textureGutter = 8
        settings.meshIslandMode = .main
        settings.meshIslandMinimumAreaPercent = 2.5
        let restored = try JSONDecoder().decode(ProcessingSettings.self, from: JSONEncoder().encode(settings))
        XCTAssertTrue(restored.optimiseVegetation)
        XCTAssertTrue(restored.recoverCliffDepth)
        XCTAssertEqual(restored.vegetationMeshToleranceMultiplier, 3)
        XCTAssertEqual(restored.vegetationTextureScale, 0.5)
        XCTAssertFalse(restored.detectLines)
        XCTAssertFalse(restored.scaleInvariantFeatures)
        XCTAssertFalse(restored.guidedAlignmentPass)
        XCTAssertEqual(restored.lineLimit, 1200)
        XCTAssertEqual(restored.lineMinimumLength, 40)
        XCTAssertEqual(restored.lineGradientThreshold, 0.04)
        XCTAssertFalse(restored.lineSplitRegions)
        XCTAssertEqual(restored.depthConcurrency, 4)
        XCTAssertEqual(restored.depthBackend, "metal-validated")
        XCTAssertEqual(restored.depthWorkerThreads, 12)
        XCTAssertEqual(restored.cloudWorkerThreads, 4)
        XCTAssertEqual(restored.cloudBatchRows, 16)
        XCTAssertEqual(restored.cloudReprojectionTolerancePixels, 0.8)
        XCTAssertEqual(restored.cloudMinimumParallaxDegrees, 1.2)
        XCTAssertEqual(restored.depthMemoryBudgetMb, 2048)
        XCTAssertEqual(restored.depthWidth, 4096)
        XCTAssertEqual(restored.depthRefinementSamples, 32)
        XCTAssertEqual(restored.depthNeighbours, 8)
        XCTAssertFalse(restored.depthRangeAutomatic)
        XCTAssertEqual(restored.depthNear, 5)
        XCTAssertEqual(restored.depthFar, 6000)
        XCTAssertTrue(restored.matchAllPairs)
        XCTAssertEqual(restored.cloudMinimumSupport, 3)
        XCTAssertEqual(restored.fusionDetailMultiplier, 2)
        XCTAssertEqual(restored.textureJpegQuality, 99)
        XCTAssertEqual(restored.textureGutter, 8)
        XCTAssertEqual(restored.meshIslandMode, .main)
        XCTAssertEqual(restored.meshIslandMinimumAreaPercent, 2.5)
        XCTAssertEqual(restored.frustumPairNeighbours, 24)
        XCTAssertEqual(restored.pairSearchDistance, 350)
    }

    func testIslandTrimmingModesRoundTripAndInvalidateMeshOnwards() throws {
        var original = ProcessingSettings()
        original.meshIslandMode = .off
        for mode in [IslandTrimMode.small, .main] {
            var settings = original
            settings.meshIslandMode = mode
            let restored = try JSONDecoder().decode(ProcessingSettings.self, from: JSONEncoder().encode(settings))
            XCTAssertEqual(restored.meshIslandMode, mode)
            XCTAssertEqual(ProcessingImpact().firstChangedStage(from: original, to: restored), .mesh)
            XCTAssertTrue(restored.summary(for: .mesh).contains(mode == .main ? "main surface only" : "0.1%"))
        }
        var changed = original
        changed.meshIslandMinimumAreaPercent = 2
        XCTAssertEqual(ProcessingImpact().firstChangedStage(from: original, to: changed), .mesh)
        XCTAssertEqual(ProcessingImpact().stages(from: .mesh), [.mesh, .texture, .export])
    }

    func testIslandModesPreserveWireNamesAndRejectInvalidValues() throws {
        for mode in IslandTrimMode.allCases {
            let source = Data(
                "{\"fusionIslandMode\":\"\(mode.rawValue)\",\"meshIslandMode\":\"\(mode.rawValue)\"}".utf8)
            let settings = try JSONDecoder().decode(ProcessingSettings.self, from: source)
            XCTAssertEqual(settings.fusionIslandMode, mode)
            XCTAssertEqual(settings.meshIslandMode, mode)
            let encoded = try XCTUnwrap(
                JSONSerialization.jsonObject(with: JSONEncoder().encode(settings)) as? [String: Any])
            XCTAssertEqual(encoded["fusionIslandMode"] as? String, mode.rawValue)
            XCTAssertEqual(encoded["meshIslandMode"] as? String, mode.rawValue)
        }
        for field in ["fusionIslandMode", "meshIslandMode"] {
            for value in ["\"invalid\"", "0", "\"0\""] {
                XCTAssertThrowsError(
                    try JSONDecoder().decode(ProcessingSettings.self, from: Data("{\"\(field)\":\(value)}".utf8)))
            }
        }
    }

    func testEarlyTrimmingAndSkyGuardRoundTripAtTheirOwnStages() throws {
        let original = try JSONDecoder().decode(ProcessingSettings.self, from: Data("{}".utf8))
        XCTAssertEqual(original.fusionIslandMode, .main)
        XCTAssertTrue(original.textureSuppressSky)
        XCTAssertEqual(original.textureSkyMarginPixels, 8)
        var changed = original
        changed.fusionIslandMode = .main
        changed.fusionIslandMinimumSizePercent = 2
        changed.textureSuppressSky = false
        changed.textureSkyMarginPixels = 16
        let restored = try JSONDecoder().decode(ProcessingSettings.self, from: JSONEncoder().encode(changed))
        XCTAssertEqual(restored.fusionIslandMode, .main)
        XCTAssertEqual(restored.fusionIslandMinimumSizePercent, 2)
        XCTAssertFalse(restored.textureSuppressSky)
        XCTAssertEqual(restored.textureSkyMarginPixels, 16)
        XCTAssertEqual(ProcessingImpact().firstChangedStage(from: original, to: restored), .fusion)
        changed = original
        changed.fusionIslandMinimumSizePercent = 2
        XCTAssertEqual(ProcessingImpact().firstChangedStage(from: original, to: changed), .fusion)
        changed = original
        changed.textureSuppressSky = false
        XCTAssertEqual(ProcessingImpact().firstChangedStage(from: original, to: changed), .texture)
        changed = original
        changed.textureSkyMarginPixels = 16
        XCTAssertEqual(ProcessingImpact().firstChangedStage(from: original, to: changed), .texture)
    }

    func testAutomaticDepthMemoryBudgetRoundTripsWithoutInvalidatingSavedMaps() throws {
        let saved = Data(#"{"depthMemoryBudgetMb":1024}"#.utf8)
        let manual = try JSONDecoder().decode(ProcessingSettings.self, from: saved)
        XCTAssertEqual(manual.depthMemoryBudgetMb, 1024)
        var automatic = manual
        automatic.depthMemoryBudgetMb = 0
        let restored = try JSONDecoder().decode(ProcessingSettings.self, from: JSONEncoder().encode(automatic))
        XCTAssertEqual(restored.depthMemoryBudgetMb, 0)
        XCTAssertNil(ProcessingImpact().firstChangedStage(from: manual, to: restored))
    }

    func testDepthBackendChangesInvalidateOnlyDifferentNumericalContracts() throws {
        var automatic = ProcessingSettings()
        XCTAssertEqual(automatic.depthBackend, "auto")
        var metal = automatic
        metal.depthBackend = "metal"
        XCTAssertNil(ProcessingImpact().firstChangedStage(from: automatic, to: metal))
        var cpu = automatic
        cpu.depthBackend = "cpu"
        XCTAssertEqual(ProcessingImpact().firstChangedStage(from: automatic, to: cpu), .depth)
        XCTAssertEqual(ProcessingImpact().firstChangedStage(from: cpu, to: automatic), .depth)
        var validated = cpu
        validated.depthBackend = "metal-validated"
        XCTAssertNil(ProcessingImpact().firstChangedStage(from: cpu, to: validated))
        let saved = Data(#"{"depthBackend":"cpu"}"#.utf8)
        automatic = try JSONDecoder().decode(ProcessingSettings.self, from: saved)
        XCTAssertEqual(automatic.depthBackend, "cpu")
    }

    func testDependencyWarningsStartAtTheEarliestAffectedStage() {
        let original = ProcessingSettings()
        var changed = original
        changed.textureJpegQuality = 99
        let impact = ProcessingImpact()
        var algorithmChanged = original
        algorithmChanged.scaleInvariantFeatures = false
        XCTAssertEqual(impact.firstChangedStage(from: original, to: algorithmChanged), .features)
        algorithmChanged = original
        algorithmChanged.guidedAlignmentPass = false
        XCTAssertEqual(impact.firstChangedStage(from: original, to: algorithmChanged), .alignment)
        XCTAssertEqual(impact.firstChangedStage(from: original, to: changed), .texture)
        changed.cloudNeighbours = 12
        XCTAssertEqual(impact.firstChangedStage(from: original, to: changed), .cloud)
        XCTAssertEqual(impact.stages(from: .cloud), [.cloud, .fusion, .mesh, .texture, .export])
        changed = original
        changed.cloudReprojectionTolerancePixels = 0.8
        XCTAssertEqual(impact.firstChangedStage(from: original, to: changed), .cloud)
        changed = original
        changed.cloudMinimumParallaxDegrees = 1.2
        XCTAssertEqual(impact.firstChangedStage(from: original, to: changed), .cloud)
        changed = original
        changed.depthRefinementSamples = 32
        XCTAssertEqual(impact.firstChangedStage(from: original, to: changed), .depth)
        changed = original
        changed.depthRangeAutomatic = false
        XCTAssertEqual(impact.firstChangedStage(from: original, to: changed), .depth)
        changed = original
        changed.depthConcurrency = 4
        changed.depthWorkerThreads = 12
        changed.cloudWorkerThreads = 4
        changed.cloudBatchRows = 16
        changed.depthMemoryBudgetMb = 2048
        XCTAssertNil(impact.firstChangedStage(from: original, to: changed))
        changed.detectLines = false
        XCTAssertEqual(impact.firstChangedStage(from: original, to: changed), .features)
        changed = original
        changed.lineGradientThreshold = 0.04
        XCTAssertEqual(impact.firstChangedStage(from: original, to: changed), .features)
        changed = original
        changed.lineSplitRegions = false
        XCTAssertEqual(impact.firstChangedStage(from: original, to: changed), .features)
        changed = original
        changed.faceLimit = 3_000_000
        XCTAssertEqual(impact.firstChangedStage(from: original, to: changed), .mesh)
        changed = original
        changed.frustumPairNeighbours = 24
        XCTAssertEqual(impact.firstChangedStage(from: original, to: changed), .matching)
        changed = original
        changed.excludeVegetationFromMatching = true
        XCTAssertEqual(impact.firstChangedStage(from: original, to: changed), .matching)
        changed = original
        changed.pairSearchDistance = 350
        XCTAssertEqual(impact.firstChangedStage(from: original, to: changed), .matching)
    }
}
