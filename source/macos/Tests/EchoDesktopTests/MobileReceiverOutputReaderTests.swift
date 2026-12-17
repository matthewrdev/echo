import XCTest

@testable import EchoDesktop

final class MobileReceiverOutputReaderTests: XCTestCase {
    func testProgressCanShowActivityBeforeFirstConfirmation() throws {
        let line = """
            {"sequence":3,"activeRequests":2,"activeUploads":2,"receivedBytes":1048576,"confirmedPhotos":0,
            "failedUploads":0,"activity":"upload","failed":false}
            """
        let update = try JSONDecoder().decode(MobileReceiverProgress.self, from: Data(line.utf8))
        XCTAssertEqual(update.status, "Receiving 2 photos…")
        XCTAssertTrue(update.summary.contains("0 photos confirmed"))
        XCTAssertFalse(update.summary.contains("100%"))
    }

    func testPairingLineArrivesBeforeReceiverExits() throws {
        let pipe = Pipe()
        let received = expectation(description: "Pairing arrives while the server remains running")
        DispatchQueue.global().async {
            MobileReceiverOutputReader(handle: pipe.fileHandleForReading).read { line in
                XCTAssertEqual(line, "pairing")
                received.fulfill()
            }
        }
        defer { try? pipe.fileHandleForWriting.close() }
        try pipe.fileHandleForWriting.write(contentsOf: Data("pairing\n".utf8))
        wait(for: [received], timeout: 3)
    }
}
