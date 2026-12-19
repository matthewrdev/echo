import XCTest

@testable import EchoMobile

final class CaptureOutputTests: XCTestCase {
    func testRememberedReceiverRequiresTheSameLinkedProject() {
        let saved = DesktopPairing(
            projectId: "buffalo", projectName: "Buffalo North", address: "", token: "", certificateSha256: "")
        XCTAssertFalse(saved.matches(linkedProjectID: nil))
        XCTAssertFalse(saved.matches(linkedProjectID: "arapiles"))
        XCTAssertTrue(saved.matches(linkedProjectID: "buffalo"))
    }

    func testIndependentOutputsAndProjectSelection() throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let library = FileCaptureLibrary(root: root, files: .default)
        let project = try library.create(name: "Survey")
        let a = try library.add(Data([1]), extension: "jpg", to: project)
        let b = try library.add(Data([2]), extension: "jpg", to: project)
        try library.savePreviewSelection([a], in: project)
        var catalog = CaptureOutputs()
        try catalog.add(name: "West", configuration: CaptureProcessingConfiguration())
        try library.saveOutputs(catalog, in: project)
        try library.savePreviewSelection([b], in: project)
        var settings = PhoneProcessingSettings()
        settings.faceLimit = 85000
        try library.saveProcessingSettings(settings, in: project)
        catalog = try library.outputs(in: project)
        let west = catalog.activeID
        try catalog.add(name: "East", configuration: try library.processingConfiguration(in: project))
        try library.saveOutputs(catalog, in: project)
        try library.savePreviewSelection([a], in: project)
        try library.saveProcessingSettings(PhoneProcessingSettings(), in: project)
        catalog = try library.outputs(in: project)
        catalog.activeID = west
        try library.saveOutputs(catalog, in: project)
        let reopened = FileCaptureLibrary(root: root, files: .default)
        XCTAssertEqual(try reopened.previewSelection(in: project), [b])
        XCTAssertEqual(try reopened.processingConfiguration(in: project).settings.faceLimit, 85000)
        catalog.activeID = nil
        try reopened.saveOutputs(catalog, in: project)
        XCTAssertEqual(try reopened.previewSelection(in: project), [a])
    }

    func testMetadataSyncDefersMissingPhoneReferences() throws {
        var local = CaptureOutputs()
        try local.add(name: "Offline", configuration: CaptureProcessingConfiguration())
        local.outputs[0].imageIds = ["phone-only"]
        func snapshot(_ outputs: [SharedOutput], photos: [String]) -> SharedProjectSnapshot {
            SharedProjectSnapshot(
                projectId: "a", revision: 1, settings: [:], outputs: outputs, polygons: [],
                demNames: [:], imageSets: [], imageIds: photos, trackVersion: "absent")
        }
        let merge = try SharedProjectMerge(local: local, remote: snapshot([], photos: []), track: nil)
        XCTAssertEqual(merge.changes.outputs.first?.imageIds, [])
        let saved = snapshot(merge.changes.outputs, photos: [])
        local.accept(saved, name: "Mac", pending: merge.pending)
        XCTAssertEqual(local.active?.imageIds, ["phone-only"])
        let retry = try SharedProjectMerge(local: local, remote: saved, track: nil)
        XCTAssertTrue(retry.changes.isEmpty)
        XCTAssertEqual(retry.pending, merge.pending)
        let uploaded = snapshot(saved.outputs, photos: ["phone-only"])
        XCTAssertEqual(
            try SharedProjectMerge(local: local, remote: uploaded, track: nil).changes.outputs, local.outputs)
    }

    func testTrackChoiceDoesNotResolveUnrelatedSettingConflicts() throws {
        let track = try PlannedTrack(
            name: "North",
            segments: [
                [
                    FlightCoordinate(latitude: 1, longitude: 2), FlightCoordinate(latitude: 1, longitude: 3),
                ]
            ])
        var snapshot = SharedProjectSnapshot(
            projectId: "a", revision: 1, settings: ["depthWidth": .number(320)],
            outputs: [], polygons: [], demNames: [:], imageSets: [], imageIds: [], track: track, trackVersion: "v1")
        var local = CaptureOutputs()
        local.accept(snapshot, name: "Desktop")
        local.settings["depthWidth"] = .number(480)
        snapshot = SharedProjectSnapshot(
            projectId: "a", revision: 2, settings: ["depthWidth": .number(720)],
            outputs: [], polygons: [], demNames: [:], imageSets: [], imageIds: [], track: track, trackVersion: "v1")
        var key = ""
        XCTAssertThrowsError(try SharedProjectMerge(local: local, remote: snapshot, track: nil)) {
            key = ($0 as? SharedSettingsConflict)?.key ?? ""
        }
        XCTAssertThrowsError(
            try SharedProjectMerge(local: local, remote: snapshot, track: nil, resolutions: [key: true])
        ) {
            XCTAssertEqual(($0 as? SharedSettingsConflict)?.key, "depthWidth")
        }
    }

    func testMergeProtectsConcurrentEditsAndWrongProject() throws {
        var output = SharedOutput(name: "West")
        output.imageIds = ["remote-only"]
        func snapshot(_ project: String, value: Double) -> SharedProjectSnapshot {
            SharedProjectSnapshot(
                projectId: project, revision: 1, settings: ["depthWidth": .number(value)],
                outputs: [output], polygons: [], demNames: [:], imageSets: [], imageIds: ["remote-only"],
                trackVersion: "absent")
        }
        var local = CaptureOutputs()
        local.accept(snapshot("a", value: 320), name: "Mac")
        local.outputs[0].name = "Phone edit"
        local.settings["depthWidth"] = .number(480)
        output.name = "Mac edit"
        let remote = snapshot("a", value: 720)
        XCTAssertThrowsError(try SharedProjectMerge(local: local, remote: snapshot("b", value: 320), track: nil))
        XCTAssertThrowsError(try SharedProjectMerge(local: local, remote: remote, track: nil))
        let merge = try SharedProjectMerge(local: local, remote: remote, track: nil, resolutions: ["depthWidth": true])
        XCTAssertEqual(merge.changes.settings?["depthWidth"], .number(480))
        XCTAssertEqual(merge.changes.outputs.first?.imageIds, ["remote-only"])
        XCTAssertNotEqual(merge.changes.outputs.first?.id, output.id)
        XCTAssertEqual(merge.copies.count, 1)
        let committed = SharedProjectSnapshot(
            projectId: "a", revision: 2, settings: local.settings,
            outputs: [output] + merge.changes.outputs, polygons: [], demNames: [:],
            imageSets: [], imageIds: ["remote-only"], trackVersion: "absent")
        let retry = try SharedProjectMerge(local: local, remote: committed, track: nil)
        XCTAssertTrue(retry.changes.isEmpty)
        XCTAssertEqual(retry.copies, merge.copies)
    }
}
