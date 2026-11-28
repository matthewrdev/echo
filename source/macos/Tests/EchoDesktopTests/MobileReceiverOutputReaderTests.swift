import XCTest

@testable import EchoDesktop

final class MobileReceiverOutputReaderTests: XCTestCase {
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
