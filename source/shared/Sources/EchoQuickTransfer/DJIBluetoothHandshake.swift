enum DJIBluetoothHandshake {
    static func deviceInformation(identity: String) -> [UInt8] {
        // Mini 3 Pro: 07/93 carries the same fixed-width app identity used by
        // the media channel, followed by a NUL, rather than a length-prefixed string.
        let bytes = Array(identity.utf8.prefix(19))
        return [1, 0x2b, 0x23, 0] + bytes + Array(repeating: 0, count: 20 - bytes.count)
    }
}
