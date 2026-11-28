public enum LocalProcessingLimits {
    public static let maximumPhotos = 200

    public static func photoLimit(deviceLimit: Int) -> Int {
        min(maximumPhotos, max(0, deviceLimit))
    }
}
