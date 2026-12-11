import CoreGraphics
import EchoMobile
import ImageIO
import XCTest

final class FieldInspectionTests: XCTestCase {
    func testRecordedSupportAngleAndLegacyAbsence() throws {
        let json = """
            {"version":1,"projectId":"p","projectName":"P","runId":"r","frame":"local","georeferenced":false,
            "cameras":[{"imageId":"a","centre":[0,0,10],"rotation":[1,0,0,0,1,0,0,0,1]},
            {"imageId":"b","centre":[10,0,0],"rotation":[1,0,0,0,1,0,0,0,1]}],
            "points":[[0,0,0]],"pointPhotos":[["a","b"]],"photos":[],"modelBytes":0}
            """
        var review = try JSONDecoder().decode(DesktopReview.self, from: Data(json.utf8))
        try review.validate()
        let sample = try XCTUnwrap(PhotoSupportSample.samples(in: review).first)
        XCTAssertEqual(sample.angleDegrees, 90, accuracy: 0.00001)
        XCTAssertEqual(sample.photoIDs.count, 2)
        XCTAssertNotNil(sample.suggestedPosition)
        review.pointPhotos = [["unknown"]]
        XCTAssertThrowsError(try review.validate())
        review.pointPhotos = nil
        XCTAssertTrue(PhotoSupportSample.samples(in: review).isEmpty)
    }

    func testResumeRejectsOtherProjectAndChangedOriginal() throws {
        func catalog(_ project: String, hash: String) throws -> DesktopPhotoCatalog {
            let text = """
                {"projectId":"\(project)","photos":[{"id":"a","name":"a.jpg","sets":[],"sha256":"\(hash)","extension":"jpg","bytes":12}]}
                """
            return try JSONDecoder().decode(DesktopPhotoCatalog.self, from: Data(text.utf8))
        }
        let hash = String(repeating: "a", count: 64)
        let original = try catalog("p", hash: hash)
        let journal = DesktopImportJournal(projectID: "p", photos: original.photos)
        let restored = try JSONDecoder().decode(DesktopImportJournal.self, from: JSONEncoder().encode(journal))
        XCTAssertEqual(restored.selection(in: original), ["a"])
        XCTAssertTrue(restored.selection(in: try catalog("other", hash: hash)).isEmpty)
        XCTAssertTrue(restored.selection(in: try catalog("p", hash: String(repeating: "b", count: 64))).isEmpty)
    }

    func testFlatExposureAndDuplicateDetection() throws {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: folder) }
        let context = try XCTUnwrap(
            CGContext(
                data: nil, width: 64, height: 64, bitsPerComponent: 8, bytesPerRow: 64,
                space: CGColorSpaceCreateDeviceGray(), bitmapInfo: CGImageAlphaInfo.none.rawValue))
        context.setFillColor(gray: 0, alpha: 1)
        context.fill(CGRect(x: 0, y: 0, width: 64, height: 64))
        let image = try XCTUnwrap(context.makeImage())
        let urls = [folder.appendingPathComponent("a.png"), folder.appendingPathComponent("b.png")]
        for url in urls {
            let destination = try XCTUnwrap(
                CGImageDestinationCreateWithURL(url as CFURL, "public.png" as CFString, 1, nil))
            CGImageDestinationAddImage(destination, image, nil)
            XCTAssertTrue(CGImageDestinationFinalize(destination))
        }
        let results = try CaptureQualityAnalyzer.analyze(urls)
        XCTAssertEqual(results.count, 2)
        XCTAssertEqual(results[0].sharpness, 0)
        XCTAssertEqual(results[0].darkFraction, 1)
        XCTAssertEqual(results[1].duplicateOf, urls[0])
    }
}
