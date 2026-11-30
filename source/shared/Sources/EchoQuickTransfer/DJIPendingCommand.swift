struct DJIPendingCommand {
    let sequence: UInt16
    let bytes: [UInt8]
    var lastSent: ContinuousClock.Instant
}
