struct DJICommandWindow {
    private var pending: [DJIPendingCommand] = []

    mutating func enqueue(sequence: UInt16, bytes: [UInt8], now: ContinuousClock.Instant) throws {
        guard pending.count < 64 else {
            throw QuickTransferError("The drone stopped acknowledging transfer commands. Reconnect and try again.")
        }
        pending.append(DJIPendingCommand(sequence: sequence, bytes: bytes, lastSent: now))
    }

    mutating func acknowledge(through sequence: UInt16) {
        // Match within the bounded outstanding window, including UInt16 wraparound.
        // Old/duplicate status packets must not acknowledge a newer command.
        guard let index = pending.firstIndex(where: { $0.sequence == sequence }) else { return }
        pending.removeFirst(index + 1)
    }

    mutating func retriesDue(at now: ContinuousClock.Instant) -> [[UInt8]] {
        var packets: [[UInt8]] = []
        for index in pending.indices where now - pending[index].lastSent >= .milliseconds(300) {
            packets.append(pending[index].bytes)
            pending[index].lastSent = now
        }
        return packets
    }
}
