import Foundation

struct DJIManifest {
    let sequence: UInt16
    private var chunks: [UInt32: [UInt8]] = [:]
    private var finalIndex: UInt32?
    private var count: Int?
    private var total: Int?

    init(sequence: UInt16) {
        self.sequence = sequence
    }

    mutating func accept(_ payload: [UInt8]) throws {
        guard payload.count >= 10, payload[0] == 0x4a, payload[1] == 1,
            DJIBytes.word(payload, 4) == sequence
        else { return }
        let length = DJIBytes.word(payload, 2)
        guard Int(length & 0x0fff) == payload.count else { throw invalid() }
        let index = DJIBytes.integer(payload, 6)
        guard index < 1024 else { throw invalid() }
        let header = index == 0 ? 18 : 10
        guard payload.count >= header else { throw invalid() }
        let bytes = Array(payload.dropFirst(header))
        if let previous = chunks[index], previous != bytes { throw invalid() }
        if index == 0 {
            count = Int(DJIBytes.integer(payload, 10))
            total = Int(DJIBytes.integer(payload, 14))
            guard count! <= 1000, total! >= 8, total! <= 1024 * 1024 else { throw invalid() }
        }
        if length & 0x1000 != 0 {
            if let finalIndex, finalIndex != index { throw invalid() }
            finalIndex = index
        }
        chunks[index] = bytes
    }

    var complete: Bool {
        guard let finalIndex, count != nil, chunks.count == Int(finalIndex) + 1 else { return false }
        return (0...finalIndex).allSatisfy { chunks[$0] != nil }
    }

    func decode() throws -> DJIManifestPage {
        guard complete, let count, let total, let finalIndex else { throw invalid() }
        let bytes = (0...finalIndex).flatMap { chunks[$0]! }
        if count == 0 {
            // Mini 3 Pro repeats the empty list header in its final zero-record reply.
            let emptyHeader = DJIBytes.hex("0000000008000000")
            guard total == 8, bytes.isEmpty || (finalIndex == 0 && bytes == emptyHeader) else {
                throw invalid()
            }
            return DJIManifestPage(photos: [], oldestIndex: nil, recordCount: 0)
        }
        guard bytes.count == total - 8 else { throw invalid() }
        guard bytes.count.isMultiple(of: count) else { throw invalid() }
        let recordSize = bytes.count / count
        // These layouts have capture evidence. Unknown firmware must not silently invent records.
        guard [67, 94].contains(recordSize) else {
            throw QuickTransferError("This drone uses an unsupported photo catalogue (\(recordSize)-byte records).")
        }
        var photos: [QuickTransferPhoto] = []
        var indices: Set<UInt32> = []
        for offset in stride(from: 0, to: bytes.count, by: recordSize) {
            let index = DJIBytes.integer(bytes, offset + 8)
            let size = Int(DJIBytes.integer(bytes, offset + 4))
            let folder = (index >> 16) & 0x3fff
            guard (100...999).contains(folder), (1...9999).contains(index & 0xffff),
                index >> 30 <= 2, size > 0, indices.insert(index).inserted
            else { throw invalid() }
            if DJIBytes.word(bytes, offset + 12) == 0 {
                photos.append(
                    QuickTransferPhoto(
                        id: index, byteCount: size, capturedAt: Self.date(DJIBytes.integer(bytes, offset))))
            }
        }
        return DJIManifestPage(photos: photos, oldestIndex: indices.min(), recordCount: count)
    }

    static func query(sequence: UInt16, cursor: UInt32) -> [UInt8] {
        // Use the Mini 3 Pro's unfiltered DJI Fly request, retaining a bounded page size.
        // The older filter produced a final reply with fewer records than its declared total.
        [0x4a, 0, 0x21, 0x10] + DJIBytes.littleEndian(sequence) + [0, 0, 0, 0]
            + DJIBytes.littleEndian(cursor) + [0x2d, 0, 0, 0, 0]
            + Array(repeating: 0, count: 8) + [0, 1, 0, 0, 0, 0]
    }

    static func proceed(sequence: UInt16) -> [UInt8] {
        [0x4a, 2, 0x0f, 0x10] + DJIBytes.littleEndian(sequence) + Array(repeating: 0, count: 9)
    }

    static func release(sequence: UInt16) -> [UInt8] {
        [0x4a, 4, 0x0e, 0x10] + DJIBytes.littleEndian(sequence) + [0, 0, 0, 0, 1, 0, 0, 0]
    }

    private func invalid() -> QuickTransferError {
        QuickTransferError("The drone's photo catalogue was incomplete or invalid. Reconnect and try again.")
    }

    private static func date(_ value: UInt32) -> Date? {
        let day = value >> 16
        let time = value & 0xffff
        let month = Int((day >> 5) & 15)
        let date = Int(day & 31)
        let hour = Int(time >> 11)
        let minute = Int((time >> 5) & 63)
        let second = Int(time & 31) * 2
        guard (1...12).contains(month), (1...31).contains(date), hour < 24, minute < 60, second < 60 else {
            return nil
        }
        return Calendar(identifier: .gregorian).date(
            from: DateComponents(
                year: 1980 + Int(day >> 9), month: month, day: date, hour: hour, minute: minute, second: second))
    }
}
