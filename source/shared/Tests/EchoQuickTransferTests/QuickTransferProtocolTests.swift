import Foundation
import XCTest

@testable import EchoQuickTransfer

final class QuickTransferProtocolTests: XCTestCase {
    func testCapturedMavicCatalogueMatchesKnownPhotoSize() throws {
        let url = try XCTUnwrap(
            Bundle.module.url(forResource: "mavic3_manifest", withExtension: "txt", subdirectory: "Fixtures"))
        let lines = try String(contentsOf: url).split(separator: "\n")
        var manifest = DJIManifest(sequence: 0xdd)
        for line in lines where line.hasPrefix("221 ") {
            let fields = line.split(separator: " ")
            try manifest.accept(DJIBytes.hex(String(fields[2])))
        }
        let page = try manifest.decode()
        XCTAssertEqual(page.recordCount, 10)
        XCTAssertEqual(page.photos.first { $0.id == 6_553_771 }?.byteCount, 11_689_984)
    }

    func testCapturedMiniRecordsAndTruncatedTransfer() throws {
        let url = try XCTUnwrap(
            Bundle.module.url(forResource: "mini3_21", withExtension: "bin", subdirectory: "Fixtures"))
        let captured = Array(try Data(contentsOf: url))
        // Upstream capture is truncated: 14 complete 67-byte records of 21 advertised.
        var truncated = DJIManifest(sequence: 12)
        try truncated.accept(chunk(index: 0, final: true, count: 21, body: captured, total: 1415))
        XCTAssertThrowsError(try truncated.decode())
        // Isolate the complete captured records to verify their documented layout independently.
        var subset = DJIManifest(sequence: 12)
        let records = Array(captured.prefix(14 * 67))
        try subset.accept(chunk(index: 0, final: true, count: 14, body: records, total: records.count + 8))
        let page = try subset.decode()
        XCTAssertEqual(page.photos.count, 6)
        XCTAssertEqual(page.photos.first?.id, 0x4064_009b)
        XCTAssertTrue(page.photos.allSatisfy { $0.storage == "Internal storage" })
    }

    func testCapturedDUMLRequestAndChecksums() throws {
        let captured = DJIBytes.hex("550d0433020700a04007077472")
        let frame = try XCTUnwrap(DUMLFrame.decode(captured))
        XCTAssertEqual(frame.command, 7)
        XCTAssertEqual(frame.receiver, 7)
        XCTAssertEqual(frame.encoded(), captured)
        var corrupt = captured
        corrupt[10] ^= 1
        XCTAssertNil(DUMLFrame.decode(corrupt))
        XCTAssertNil(DUMLFrame.decode(Array(captured.dropLast())))
    }

    func testFragmentedLargeFramesAndNoiseResynchronization() {
        let frame = DUMLFrame(set: 0, command: 0x27, payload: Array(repeating: 0x7b, count: 999))
        let bytes = frame.encoded()
        var parser = DUMLStream()
        XCTAssertTrue(parser.append([0xff, 0x55, 0, 0, 0] + Array(bytes.prefix(317))).isEmpty)
        XCTAssertEqual(parser.append(Array(bytes.dropFirst(317))), [frame])
        XCTAssertEqual(parser.append(bytes + bytes), [frame, frame])
    }

    func testCapturedCatalogueRequests() {
        var capturedMini3ProQuery = DJIBytes.hex(
            "4a0021100c000000000001000000ffff0000000000000000000000000100000000")
        // Keep the captured filters, but ask for at most 45 records per page.
        capturedMini3ProQuery.replaceSubrange(14..<16, with: [45, 0])
        XCTAssertEqual(
            DJIManifest.query(sequence: 12, cursor: 1),
            capturedMini3ProQuery)
        XCTAssertEqual(DJIManifest.proceed(sequence: 5), DJIBytes.hex("4a020f100500000000000000000000"))
        XCTAssertEqual(DJIManifest.release(sequence: 5), DJIBytes.hex("4a040e1005000000000001000000"))
    }

    func testMini3ProReplyCannotSilentlyDropAnAdvertisedPhoto() throws {
        // Captured Echo reply: final chunk, two advertised records, only one 67-byte record.
        // Keep validation strict even when the transport and checksums are valid.
        let header = DJIBytes.hex("4a0155100c0000000000020000008e000000")
        var manifest = DJIManifest(sequence: 12)
        try manifest.accept(header + record(stride: 67, id: 0x0064_0003))
        XCTAssertTrue(manifest.complete)
        XCTAssertThrowsError(try manifest.decode())

        // DJI Fly's unfiltered reply carries both advertised records.
        let completeHeader = DJIBytes.hex("4a0198100c0000000000020000008e000000")
        var complete = DJIManifest(sequence: 12)
        try complete.accept(
            completeHeader + record(stride: 67, id: 0x0064_0003) + record(stride: 67, id: 0x0064_0002))
        XCTAssertEqual(try complete.decode().photos.map(\.id), [0x0064_0003, 0x0064_0002])
    }

    func testMiniAndMavicLayoutsIncludeInternalStorageAndPreserveSizes() throws {
        for stride in [67, 94] {
            var manifest = DJIManifest(sequence: 12)
            let body = record(stride: stride, id: 0x4064_0001)
            try manifest.accept(chunk(index: 0, final: true, count: 1, body: body, total: body.count + 8))
            let page = try manifest.decode()
            XCTAssertEqual(page.recordCount, 1)
            XCTAssertEqual(page.photos.first?.id, 0x4064_0001)
            XCTAssertEqual(page.photos.first?.storage, "Internal storage")
            XCTAssertEqual(page.photos.first?.byteCount, 1_234_567)
            XCTAssertNotNil(page.photos.first?.capturedAt)
            XCTAssertEqual(
                page.photos.first?.originalPath,
                "/v1?file_index=1080295425&file_subtype=0&file_seg_subindex=0")
        }
    }

    func testOutOfOrderCatalogueRequiresEveryChunkAndRejectsConflicts() throws {
        let body = record(stride: 67, id: 0x0064_0002) + record(stride: 67, id: 0x0064_0001)
        var manifest = DJIManifest(sequence: 12)
        let first = chunk(index: 0, final: false, count: 2, body: Array(body.prefix(70)), total: body.count + 8)
        let last = chunk(index: 1, final: true, count: 2, body: Array(body.dropFirst(70)), total: body.count + 8)
        try manifest.accept(last)
        XCTAssertThrowsError(try manifest.decode())
        try manifest.accept(first)
        try manifest.accept(first)
        XCTAssertEqual(try manifest.decode().photos.count, 2)
        var conflict = first
        conflict[20] ^= 1
        XCTAssertThrowsError(try manifest.accept(conflict))
    }

    func testUnknownLayoutsAndTruncationFailInsteadOfInventingPhotos() throws {
        for stride in [66, 95] {
            var manifest = DJIManifest(sequence: 12)
            let body = record(stride: stride, id: 0x0064_0001)
            try manifest.accept(chunk(index: 0, final: true, count: 1, body: body, total: body.count + 8))
            XCTAssertThrowsError(try manifest.decode())
        }
        var manifest = DJIManifest(sequence: 12)
        let body = record(stride: 67, id: 0x0064_0001)
        try manifest.accept(chunk(index: 0, final: true, count: 1, body: body, total: body.count + 9))
        XCTAssertThrowsError(try manifest.decode())
    }

    func testCapturedMini3ProEmptyCatalogueAndMalformedTrailers() throws {
        let captured = DJIBytes.hex("4a011a100c000000000000000000080000000000000008000000")
        var manifest = DJIManifest(sequence: 12)
        try manifest.accept(captured)
        let page = try manifest.decode()
        XCTAssertEqual(page.recordCount, 0)
        XCTAssertTrue(page.photos.isEmpty)
        XCTAssertNil(page.oldestIndex)

        for offset in [14, 18, 22] {
            var corrupt = captured
            corrupt[offset] ^= 1
            var invalid = DJIManifest(sequence: 12)
            try invalid.accept(corrupt)
            XCTAssertThrowsError(try invalid.decode())
        }
    }

    func testVideoOnlyPageStillAdvancesCursor() throws {
        var body = record(stride: 67, id: 0x0064_0001)
        body[12] = 8
        var manifest = DJIManifest(sequence: 12)
        try manifest.accept(chunk(index: 0, final: true, count: 1, body: body, total: body.count + 8))
        let page = try manifest.decode()
        XCTAssertTrue(page.photos.isEmpty)
        XCTAssertEqual(page.oldestIndex, 0x0064_0001)
    }

    func testTransportRejectsWrongSessionAndCorruptHeader() {
        let bytes = DJIDatagram.encode(type: 3, session: 0x1234, sequence: 0x5678, payload: [1, 2, 3])
        XCTAssertEqual(DJIDatagram.decode(bytes, session: 0x1234)?.payload, [1, 2, 3])
        XCTAssertNil(DJIDatagram.decode(bytes, session: 0x4321))
        var corrupt = bytes
        corrupt[4] ^= 1
        XCTAssertNil(DJIDatagram.decode(corrupt, session: 0x1234))
    }

    private func record(stride: Int, id: UInt32) -> [UInt8] {
        var bytes = Array(repeating: UInt8(0), count: stride)
        bytes.replaceSubrange(0..<4, with: DJIBytes.littleEndian(UInt32(0x5cec_b9fb)))
        bytes.replaceSubrange(4..<8, with: DJIBytes.littleEndian(UInt32(1_234_567)))
        bytes.replaceSubrange(8..<12, with: DJIBytes.littleEndian(id))
        return bytes
    }

    private func chunk(index: UInt32, final: Bool, count: UInt32, body: [UInt8], total: Int) -> [UInt8] {
        let header = index == 0 ? 18 : 10
        let length = UInt16(header + body.count) | (final ? 0x1000 : 0)
        var bytes: [UInt8] =
            [0x4a, 1] + DJIBytes.littleEndian(length) + DJIBytes.littleEndian(UInt16(12))
            + DJIBytes.littleEndian(index)
        if index == 0 { bytes += DJIBytes.littleEndian(count) + DJIBytes.littleEndian(UInt32(total)) }
        return bytes + body
    }
}
