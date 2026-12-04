import XCTest

@testable import EchoDesktop

final class PhotoTrimmingTests: XCTestCase {
    func testPresetsRelaxCaptureCriteriaAndOverridesBecomeCustom() {
        let conservative = PhotoTrimmingPreset.conservative.options
        let balanced = PhotoTrimmingPreset.balanced.options
        let aggressive = PhotoTrimmingPreset.aggressive.options
        XCTAssertEqual(PhotoTrimmingOptions().preset, .balanced)
        XCTAssertLessThan(conservative.horizontalPercent, balanced.horizontalPercent)
        XCTAssertLessThan(balanced.horizontalPercent, aggressive.horizontalPercent)
        XCTAssertLessThan(conservative.altitudePercent, balanced.altitudePercent)
        XCTAssertLessThan(balanced.altitudePercent, aggressive.altitudePercent)
        XCTAssertGreaterThan(conservative.minimumOverlapPercent, balanced.minimumOverlapPercent)
        XCTAssertGreaterThan(balanced.minimumOverlapPercent, aggressive.minimumOverlapPercent)
        XCTAssertGreaterThan(conservative.minimumCaptureLikenessPercent, balanced.minimumCaptureLikenessPercent)
        XCTAssertGreaterThan(balanced.minimumCaptureLikenessPercent, aggressive.minimumCaptureLikenessPercent)
        var custom = balanced
        custom.horizontalPercent = 12
        XCTAssertNil(custom.preset)
        custom = PhotoTrimmingPreset.aggressive.options
        XCTAssertEqual(custom.preset, .aggressive)
    }

    func testPreviewSendsOverridesWithoutApplyingAndCleansTemporarySettings() async throws {
        let cli = TestPhotoTrimmingCLIClient()
        let client = CLIProjectClient(cli: cli)
        var options = PhotoTrimmingOptions()
        options.horizontalPercent = 12
        options.altitudePercent = 4
        options.minimumOverlapPercent = 75
        let result = try await client.photoTrimming(root: "/tmp/project", options: options, applyRevision: nil)
        XCTAssertEqual(cli.options, options)
        XCTAssertFalse(cli.arguments.contains("--apply"))
        XCTAssertEqual(result.plan.revision, 12)
        let index = try XCTUnwrap(cli.arguments.firstIndex(of: "--settings"))
        XCTAssertFalse(FileManager.default.fileExists(atPath: cli.arguments[index + 1]))
    }

    func testApplySendsPreviewRevisionAndSameSettings() async throws {
        let cli = TestPhotoTrimmingCLIClient()
        let client = CLIProjectClient(cli: cli)
        let options = PhotoTrimmingOptions()
        _ = try await client.photoTrimming(root: "/tmp/project", options: options, applyRevision: 12)
        XCTAssertEqual(cli.options, options)
        XCTAssertEqual(Array(cli.arguments.suffix(3)), ["--apply", "--revision", "12"])
    }
}
