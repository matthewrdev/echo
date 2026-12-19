import XCTest
import simd

@testable import EchoMobile

final class FieldCheckTests: XCTestCase {
    func testReferencesUseMatchingHashesAndExcludeUnreadableFiles() throws {
        let hash = String(repeating: "a", count: 64)
        let good = URL(fileURLWithPath: "/1-" + hash + ".jpg")
        let missing = URL(fileURLWithPath: "/missing.jpg")
        let review = try JSONDecoder().decode(
            DesktopReview.self,
            from: Data(
                """
                {"version":1,"projectId":"a","projectName":"A","runId":"b","frame":"local","georeferenced":false,
                "cameras":[],"points":[],"photos":[{"id":"x","name":"test","hash":"\(hash)","placed":false}],"modelBytes":0}
                """.utf8))
        let results = [
            CaptureQualityResult(url: good, sharpness: 90, darkFraction: 0, brightFraction: 0, fingerprint: 0),
            CaptureQualityResult(
                url: missing, sharpness: 0, darkFraction: 0, brightFraction: 0, fingerprint: 0, failure: "missing"),
        ]
        let check = FieldCheck(results: results, review: review)
        XCTAssertEqual(check.references, [good])
        XCTAssertEqual(check.registeredCount, 0)
        XCTAssertEqual(check.uncheckedCount, 1)
        XCTAssertTrue(FieldCheck(results: results, review: nil).references.isEmpty)
    }

    func testSpatialTargetsSeparateDistantPatchesAndUseAvailableReferences() throws {
        var review = try JSONDecoder().decode(
            DesktopReview.self,
            from: Data(
                """
                {"version":1,"projectId":"p","projectName":"P","runId":"r","frame":"local","georeferenced":false,
                "cameras":[{"imageId":"a","centre":[0,0,10],"rotation":[1,0,0,0,1,0,0,0,1]},
                {"imageId":"b","centre":[1,0,10],"rotation":[1,0,0,0,1,0,0,0,1]}],
                "points":[[-0.1,0,0],[0.1,0,0],[5,0,0]],"pointPhotos":[["a","b"],["b","a"],["a","b"]],
                "photos":[{"id":"a","name":"A","hash":"aa","placed":true},{"id":"b","name":"B","hash":"bb","placed":true}],"modelBytes":0}
                """.utf8))
        let url = URL(fileURLWithPath: "/aa.jpg")
        let result = CaptureQualityResult(url: url, sharpness: 100, darkFraction: 0, brightFraction: 0, fingerprint: 0)
        let check = FieldCheck(results: [result], review: review)
        XCTAssertEqual(check.recaptureTargets.map(\.pointCount), [2, 1])
        let target = try XCTUnwrap(check.recaptureTargets.first)
        XCTAssertEqual(target.referenceIDs, ["a"])
        XCTAssertEqual(target.references, [url])
        XCTAssertEqual(target.minimum.x, -0.1)
        XCTAssertEqual(target.maximum.x, 0.1)
        XCTAssertEqual(target.centre, .zero)
        XCTAssertLessThan(target.illustrativeCameraPosition.x, 0)
        XCTAssertEqual(simd_length(target.cameraDirection), 1, accuracy: 1e-9)
        let ray = target.centre - target.illustrativeCameraPosition
        XCTAssertEqual(simd_length(ray), 10, accuracy: 1e-9)
        XCTAssertEqual(simd_dot(simd_normalize(ray), target.cameraDirection), 1, accuracy: 1e-9)
        XCTAssertEqual(acos(-target.cameraDirection.z) * 180 / .pi, 25, accuracy: 1e-9)
        XCTAssertNoThrow(try JSONEncoder().encode(check))
        XCTAssertTrue(FieldCheck(results: [], review: review).recaptureTargets.isEmpty)
        review.points = [[0, 0, 10], [0, 0, 9]]
        review.pointPhotos = [["a", "b"], ["a", "b"]]
        XCTAssertTrue(FieldCheck(results: [result], review: review).recaptureTargets.isEmpty)
    }

    func testNotesSurviveRenameAndKeepPhotoPositionAndAudio() throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let library = FileCaptureLibrary(root: root, files: .default)
        let project = try library.create(name: "Field")
        let photo = try library.add(Data([1]), extension: "jpg", to: project)
        let location = PhotoLocation(latitude: 1, longitude: 2, accuracy: nil, heading: nil)
        let note = try FieldNote(text: "  roof ", photo: photo, location: location, audio: Data([1, 2]))
        XCTAssertThrowsError(try FieldNote(text: " ", photo: nil, location: nil, audio: nil))
        XCTAssertTrue(try library.fieldNotes(in: project).isEmpty)
        try library.saveFieldNotes([note], in: project)
        let renamed = try library.rename(project, to: "Cliff")
        let saved = try XCTUnwrap(library.fieldNotes(in: renamed).first)
        XCTAssertEqual(saved.text, "roof")
        XCTAssertEqual(saved.photoName, photo.lastPathComponent)
        XCTAssertEqual(saved.latitude, 1)
        XCTAssertEqual(saved.audio, note.audio)
    }
}
