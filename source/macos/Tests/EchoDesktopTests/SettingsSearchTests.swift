import XCTest

@testable import EchoDesktop

final class SettingsSearchTests: XCTestCase {
    func testSceneUnderstandingIsAvailableWithoutCustomAndOwnsSemanticSearchResults() throws {
        let index = SettingsSearchIndex()
        XCTAssertFalse(ProjectSettingsSection.sceneUnderstanding.requiresCustom)
        let keys: [ProcessingSettingsKey] = [
            .semanticMode, .semanticResolutionDivisor, .depthSuppressSky, .textureSuppressSky,
            .textureSkyMarginPixels, .excludeVegetationFromMatching, .optimiseVegetation,
            .vegetationMeshToleranceMultiplier, .vegetationTextureScale, .recoverCliffDepth,
        ]
        var settings = ProcessingSettings()
        settings.semanticMode = .off
        for key in keys {
            let matches = index.items.filter { $0.key == key }
            XCTAssertEqual(matches.count, 1)
            let item = try XCTUnwrap(matches.first)
            XCTAssertEqual(item.section, .sceneUnderstanding)
            XCTAssertEqual(
                item.unavailableReason(settings: settings, sceneGraphEnabled: false) == nil, key == .semanticMode)
        }
        XCTAssertEqual(index.search("model availability").first?.item.targetID, "semanticModel")
        XCTAssertEqual(index.search("scene understanding").first?.item.section, .sceneUnderstanding)
    }

    func testPhotoDeduplicationSearchTargetsImagesRatherThanProcessingStages() throws {
        let index = SettingsSearchIndex()
        for query in ["deduplicate photos", "similar photos", "trim", "discard duplicates"] {
            let result = try XCTUnwrap(index.search(query).first, query)
            XCTAssertEqual(result.item.section, .images, query)
            XCTAssertEqual(result.item.targetID, "trimSimilarPhotos", query)
            XCTAssertNil(result.item.key)
        }
    }

    func testExactControlNamesRankFirst() {
        let index = SettingsSearchIndex()
        for item in index.items {
            let results = index.search(item.title)
            XCTAssertTrue(results.contains { $0.id == item.id }, item.title)
            XCTAssertEqual(results.first?.item.title, item.title, item.title)
        }
    }

    func testSearchCrossesSectionBoundaries() {
        let matches = SettingsSearchIndex().search("memory")
        let sections = Set(matches.map { $0.item.stage?.rawValue ?? "general" })
        XCTAssertTrue(sections.isSuperset(of: ["general", "depth", "fusion", "texture"]))
        XCTAssertTrue(matches.contains { $0.item.key == .processingMemoryBudgetMb })
        XCTAssertTrue(matches.contains { $0.item.key == .depthMemoryBudgetMb })
    }

    func testRelatedConceptsAndNaturalPhrasesFindSettings() {
        let index = SettingsSearchIndex()
        XCTAssertTrue(index.search("trees").contains { $0.item.key == .optimiseVegetation })
        XCTAssertTrue(index.search("fill holes").contains { $0.item.key == .meshCompleteSurface })
        XCTAssertTrue(index.search("make texture sharper").contains { $0.item.key == .textureSize })
        XCTAssertTrue(index.search("use less memory").contains { $0.item.key == .processingMemoryBudgetMb })
        XCTAssertTrue(index.search("smaller model file").contains { $0.item.key == .faceLimit })
        XCTAssertTrue(index.search("washed out").contains { $0.item.key == .textureCorrectLensFlare })
        XCTAssertTrue(index.search("faster processing").contains { $0.item.key == .computeBackend })
    }

    func testSpellingPrefixesCaseAndWireKeysAreTolerated() {
        let index = SettingsSearchIndex()
        XCTAssertTrue(index.search("vegatation").contains { $0.item.key == .optimiseVegetation })
        XCTAssertTrue(index.search("triang").contains { $0.item.key == .faceLimit })
        XCTAssertTrue(index.search("COLÓUR").contains { $0.item.key == .textureColourEnhancement })
        XCTAssertTrue(index.search("depthWidth").contains { $0.item.key == .depthWidth })
    }

    func testEmptyAndUnrelatedQueriesDoNotHighlightEverything() {
        let index = SettingsSearchIndex()
        for query in ["", "  \n ", "how can I", "☃", "banana spaceship", "memory banana"] {
            XCTAssertTrue(index.search(query).isEmpty, query)
        }
    }

    func testInactiveSettingsRemainSearchableWithoutMutatingTheirPrerequisites() throws {
        var settings = ProcessingSettings()
        settings.optimiseVegetation = false
        settings.depthRangeAutomatic = true
        settings.textureReuseIslands = false
        let index = SettingsSearchIndex()
        for key in [ProcessingSettingsKey.vegetationTextureScale, .depthNear, .textureReuseColourTolerance] {
            let item = try XCTUnwrap(index.items.first { $0.key == key })
            XCTAssertTrue(index.search(item.title).contains { $0.id == item.id })
            XCTAssertNotNil(item.unavailableReason(settings: settings, sceneGraphEnabled: true))
        }
        XCTAssertFalse(settings.optimiseVegetation)
        XCTAssertTrue(settings.depthRangeAutomatic)
        XCTAssertFalse(settings.textureReuseIslands)
        settings.optimiseVegetation = true
        let vegetation = try XCTUnwrap(index.items.first { $0.key == .vegetationTextureScale })
        XCTAssertNil(vegetation.unavailableReason(settings: settings, sceneGraphEnabled: true))
    }

    func testCleanupModesAreEditableAndThresholdsDependOnSmallRegionMode() throws {
        var settings = ProcessingSettings()
        XCTAssertEqual(settings.fusionIslandMode, .main)
        XCTAssertEqual(settings.meshIslandMode, .main)
        let index = SettingsSearchIndex()
        for key in [ProcessingSettingsKey.fusionIslandMode, .meshIslandMode] {
            let item = try XCTUnwrap(index.items.first { $0.key == key })
            XCTAssertNil(item.unavailableReason(settings: settings, sceneGraphEnabled: true))
            XCTAssertTrue(index.search("main hull").contains { $0.item.key == key })
        }
        for key in [ProcessingSettingsKey.fusionIslandMinimumSizePercent, .meshIslandMinimumAreaPercent] {
            let item = try XCTUnwrap(index.items.first { $0.key == key })
            XCTAssertNotNil(item.unavailableReason(settings: settings, sceneGraphEnabled: true))
        }
        settings.fusionIslandMode = .small
        settings.meshIslandMode = .small
        for key in [ProcessingSettingsKey.fusionIslandMinimumSizePercent, .meshIslandMinimumAreaPercent] {
            let item = try XCTUnwrap(index.items.first { $0.key == key })
            XCTAssertNil(item.unavailableReason(settings: settings, sceneGraphEnabled: true))
        }
    }

    func testSharedSettingHasDistinctSectionDestinations() throws {
        let items = SettingsSearchIndex().items.filter { $0.key == .faceLimit }
        XCTAssertEqual(items.count, 2)
        XCTAssertEqual(Set(items.map(\.id)).count, 2)
        let general = try XCTUnwrap(items.first { $0.stage == nil })
        let mesh = try XCTUnwrap(items.first { $0.stage == .mesh })
        let settings = ProcessingSettings()
        XCTAssertNotNil(general.unavailableReason(settings: settings, sceneGraphEnabled: true))
        XCTAssertNil(mesh.unavailableReason(settings: settings, sceneGraphEnabled: true))
    }
}
