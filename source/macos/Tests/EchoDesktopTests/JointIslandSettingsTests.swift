import XCTest

@testable import EchoDesktop

final class JointIslandSettingsTests: XCTestCase {
    func testBalancedAndLegacySettingsDisableJointSolving() throws {
        XCTAssertFalse(ProcessingSettings().textureJointSolve)
        let legacy = try JSONDecoder().decode(ProcessingSettings.self, from: Data("{}".utf8))
        XCTAssertFalse(legacy.textureJointSolve)
        let encoded = try XCTUnwrap(
            JSONSerialization.jsonObject(with: JSONEncoder().encode(legacy)) as? [String: Any])
        XCTAssertEqual(encoded["textureJointSolve"] as? Bool, false)
    }

    func testExplicitValuesRoundTripAndInvalidateOnlyTexture() throws {
        for enabled in [false, true] {
            let json = "{\"textureJointSolve\":\(enabled)}"
            let original = try JSONDecoder().decode(ProcessingSettings.self, from: Data(json.utf8))
            XCTAssertEqual(original.textureJointSolve, enabled)
            let restored = try JSONDecoder().decode(
                ProcessingSettings.self, from: JSONEncoder().encode(original))
            XCTAssertEqual(restored.textureJointSolve, enabled)
            XCTAssertNil(ProcessingImpact().firstChangedStage(from: original, to: restored))
            var changed = original
            changed.textureJointSolve.toggle()
            XCTAssertEqual(ProcessingImpact().firstChangedStage(from: original, to: changed), .texture)
        }
    }

    func testSearchFindsLargerIslandControlForModelsAndSceneGraphs() throws {
        let index = SettingsSearchIndex()
        let item = try XCTUnwrap(index.items.first { $0.key == .textureJointSolve })
        XCTAssertEqual(item.stage, .texture)
        for query in ["Joint island solving", "larger islands", "fewer seams", "textureJointSolve"] {
            XCTAssertTrue(index.search(query).contains { $0.id == item.id }, query)
        }
        var settings = ProcessingSettings()
        XCTAssertNil(item.unavailableReason(settings: settings, sceneGraphEnabled: false))
        settings.processingKind = .lod
        XCTAssertNil(item.unavailableReason(settings: settings, sceneGraphEnabled: true))
    }

    func testProcessingWarningIsShownOnlyWhenJointSolvingIsEnabled() {
        var settings = ProcessingSettings()
        settings.textureJointSolve = true
        XCTAssertNotNil(ProcessingTimeWarnings(settings: settings).message(for: .textureJointSolve))
        settings.textureJointSolve = false
        XCTAssertNil(ProcessingTimeWarnings(settings: settings).message(for: .textureJointSolve))
    }
}
