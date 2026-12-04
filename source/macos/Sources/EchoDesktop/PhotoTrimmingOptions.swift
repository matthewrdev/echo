struct PhotoTrimmingOptions: Codable, Equatable {
    var reduceOverlap = true
    var horizontalPercent = 10.0
    var altitudePercent = 5.0
    var directionPercent = 15.0
    var minimumOverlapPercent = 75.0
    var minimumSimilarityPercent = 92.0
    var minimumCaptureLikenessPercent = 65.0

    var preset: PhotoTrimmingPreset? {
        PhotoTrimmingPreset.allCases.first { $0.options == self }
    }
}
