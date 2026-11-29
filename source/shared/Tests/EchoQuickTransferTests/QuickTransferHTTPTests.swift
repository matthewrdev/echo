import Foundation
import Network
import XCTest

@testable import EchoQuickTransfer

final class QuickTransferHTTPTests: XCTestCase {
    @MainActor
    func testTemporaryDownloadSurvivesAsynchronousNetworkCallbacks() async throws {
        let expected = Data([0xff, 0xd8, 1, 0xff, 0xd9])
        let server = try LocalDroneHTTPServer(body: expected)
        let port = try await server.start()
        defer { server.stop() }
        let result = try await DJIHTTPDownload(
            connection: NWConnection(host: "127.0.0.1", port: port, using: .tcp), limit: expected.count, range: false
        ).fetch(path: "/photo", prefix: nil)
        XCTAssertEqual(result, expected)
    }

    func testFragmentedDownloadPreservesOriginalBytes() throws {
        var response = DJIHTTPResponse(limit: 5, range: false)
        try response.append(Data("HTTP/1.1 200 OK\r\nContent-Len".utf8))
        XCTAssertFalse(response.complete)
        try response.append(Data("gth: 5\r\n\r\n".utf8) + Data([0xff, 0xd8]))
        XCTAssertFalse(response.complete)
        try response.append(Data([1, 0xff, 0xd9]))
        XCTAssertTrue(response.complete)
        XCTAssertEqual(response.body, Data([0xff, 0xd8, 1, 0xff, 0xd9]))
    }

    func testRangeMustBeHonoredAndBounded() throws {
        var response = DJIHTTPResponse(limit: 3, range: true)
        try response.append(
            Data("HTTP/1.1 206 Partial Content\r\nContent-Length: 3\r\nContent-Range: bytes 0-2/90000\r\n\r\nabc".utf8))
        XCTAssertTrue(response.complete)
        var ignored = DJIHTTPResponse(limit: 3, range: true)
        XCTAssertThrowsError(try ignored.append(Data("HTTP/1.1 200 OK\r\nContent-Length: 90000\r\n\r\n".utf8)))
    }

    func testRejectsRedirectsOversizeAndAmbiguousLengths() {
        for headers in [
            "HTTP/1.1 302 Found\r\nContent-Length: 1\r\nLocation: http://example.com",
            "HTTP/1.1 200 OK\r\nContent-Length: 999999999",
            "HTTP/1.1 200 OK\r\nContent-Length: 1\r\nContent-Length: 2",
            "HTTP/1.1 200 OK\r\nContent-Length: 1\r\nTransfer-Encoding: chunked",
        ] {
            var response = DJIHTTPResponse(limit: 4, range: false)
            XCTAssertThrowsError(try response.append(Data((headers + "\r\n\r\n").utf8)))
        }
    }
}
