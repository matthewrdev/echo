import XCTest

@testable import EchoQuickTransfer

final class QuickTransferDiagnosticsTests: XCTestCase {
    func testPacketFloodKeepsDiagnosticsBoundedAndOmitsPayloads() {
        let logger = ProtocolRecordingLogger()
        var diagnostics = DJIProtocolDiagnostics(logger: logger)
        for index in 0..<1000 {
            let frame = DUMLFrame(set: 0x51, command: UInt8(index % 256), payload: Array("PRIVATE-SERIAL".utf8))
            var scanner = DUMLStream()
            let frames = scanner.append(frame.encoded())
            diagnostics.received(
                DJIDatagram(type: 1, sequence: 0, payload: Array(repeating: 0, count: index)),
                frames: frames, scanner: scanner)
            diagnostics.rejected(reason: "sessionMismatch", byteCount: 20)
        }
        diagnostics.summarize(stage: "mediaChallenge", challengeReceived: false, serialDecoded: false)
        XCTAssertEqual(logger.records["drone.protocol.datagram"]?.count, 12)
        XCTAssertEqual(logger.records["drone.protocol.frame"]?.count, 24)
        XCTAssertEqual(logger.records["drone.protocol.datagramRejected"]?.count, 1)
        let summary = logger.records["drone.protocol.summary"]?.first
        XCTAssertEqual(summary?["datagrams"], "1000")
        XCTAssertEqual(summary?["rejectedDatagrams"], "1000")
        XCTAssertEqual(summary?["frames"], "1000")
        XCTAssertEqual(summary?["datagramTypes"], "1:1000")
        XCTAssertFalse(String(describing: logger.records).contains("PRIVATE-SERIAL"))
    }

    func testScannerDistinguishesIncompleteFramesFromChecksumFailures() {
        let frame = DUMLFrame(set: 0x51, command: 8, payload: [1, 2, 3])
        let bytes = frame.encoded()
        var scanner = DUMLStream()
        XCTAssertTrue(scanner.append(Array(bytes.prefix(10))).isEmpty)
        XCTAssertEqual(scanner.bufferedByteCount, 10)
        XCTAssertEqual(scanner.invalidChecksums, 0)
        XCTAssertEqual(scanner.append(Array(bytes.dropFirst(10))), [frame])
        XCTAssertEqual(scanner.bufferedByteCount, 0)
        var corrupt = bytes
        corrupt[corrupt.count - 1] ^= 1
        XCTAssertTrue(scanner.append(corrupt).isEmpty)
        XCTAssertEqual(scanner.invalidChecksums, 1)
        XCTAssertEqual(scanner.append(bytes), [frame])
        XCTAssertEqual(scanner.invalidChecksums, 0)
    }
}
