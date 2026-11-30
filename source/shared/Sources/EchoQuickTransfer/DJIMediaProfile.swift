enum DJIMediaProfile: String, CaseIterable {
    // Mini 3 Pro: captured from DJI Fly on the test aircraft, including the confirmation suffix.
    case mini3Pro = "05ff040100"
    case mini3 = "05ff040200"
    case mavic3 = "0501040100"

    var confirmationSuffix: [UInt8] {
        self == .mini3Pro ? [0, 0, 0, 0] : []
    }
}
