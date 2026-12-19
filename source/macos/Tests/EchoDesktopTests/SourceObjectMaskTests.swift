import XCTest

@testable import EchoDesktop

final class SourceObjectMaskTests: XCTestCase {
    func testMaskDecodesAndRejectsIncompletePixels() throws {
        let bytes = Data(#"{"imageId":"a","mask":{"width":3,"height":1,"labels":"AAEC"},"exclusionRegions":[]}"#.utf8)
        let result = try JSONDecoder().decode(ObjectMaskResult.self, from: bytes)
        let image = try XCTUnwrap(result.mask.overlay())
        XCTAssertEqual(image.width, 3)
        XCTAssertEqual(image.height, 1)
        XCTAssertNil(SourceObjectMask(width: 3, height: 1, labels: Data([1])).overlay())
    }
}
