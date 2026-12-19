import Foundation

public enum CaptureRecommendations {
    public static func photos(_ results: [CaptureQualityResult]) -> [CaptureRecommendation] {
        var items: [CaptureRecommendation] = []
        let unreadable = results.filter { $0.failure != nil }
        let blurred = results.filter { $0.failure == nil && $0.sharpness < 60 }
        let exposed = results.filter { $0.failure == nil && ($0.darkFraction > 0.35 || $0.brightFraction > 0.35) }
        if !unreadable.isEmpty {
            items.append(
                CaptureRecommendation(
                    id: "unreadable", title: "Check \(unreadable.count) unreadable photographs",
                    action: "Import the originals again before processing. These files could not be decoded."))
        }
        if !blurred.isEmpty {
            items.append(
                CaptureRecommendation(
                    id: "blur", title: "Review \(blurred.count) low-detail photographs",
                    action:
                        "Inspect the flagged photos at full size. If blurred, retake from the same viewpoints with a steady camera and more light. Low-texture subjects can also trigger this check."
                ))
        }
        if !exposed.isEmpty {
            items.append(
                CaptureRecommendation(
                    id: "exposure", title: "Review \(exposed.count) clipped photographs",
                    action:
                        "Retake views with lost shadow or highlight detail using a more balanced exposure. Keep useful overlap with neighbouring photos."
                ))
        }
        if results.count < 3 {
            items.append(
                CaptureRecommendation(
                    id: "few", title: "Add overlapping photographs",
                    action:
                        "Local reconstruction needs at least three photos. Move around the subject while keeping recognisable details visible in adjacent views."
                ))
        }
        return items
    }

    public static func reconstruction(_ review: DesktopReview) -> [CaptureRecommendation] {
        reconstruction(review, samples: PhotoSupportSample.samples(in: review))
    }

    static func reconstruction(_ review: DesktopReview, samples: [PhotoSupportSample]) -> [CaptureRecommendation] {
        var items: [CaptureRecommendation] = []
        let unregistered =
            review.quality?.photos.filter { !$0.registered }.map(\.id)
            ?? review.photos.filter { !$0.placed }.map(\.id)
        if !unregistered.isEmpty {
            items.append(
                CaptureRecommendation(
                    id: "registration", title: "Connect \(unregistered.count) unregistered photographs",
                    action:
                        "Add overlapping views between these photographs and the registered capture. Check for blur, moving subjects, and repeated texture before excluding a photo.",
                    photoIDs: unregistered))
        }
        if let quality = review.quality {
            if quality.connectedComponents > 1 {
                items.append(
                    CaptureRecommendation(
                        id: "connections", title: "Connect \(quality.connectedComponents) camera groups",
                        action:
                            "Capture intermediate viewpoints that share visible details with both groups. Inspect camera connections in the quality report."
                    ))
            }
            let highError = quality.photos.filter { ($0.p95Error ?? 0) > 4 }.map(\.id)
            if !highError.isEmpty {
                items.append(
                    CaptureRecommendation(
                        id: "residuals", title: "Inspect \(highError.count) inconsistent photographs",
                        action:
                            "Review these high-residual images for movement, blur, repeated patterns, or a calibration mismatch. Compare with nearby registered views.",
                        photoIDs: highError))
            }
        }
        let weak = samples.filter { $0.photoIDs.count >= 2 && $0.angleDegrees < 15 }
        if !weak.isEmpty {
            items.append(
                CaptureRecommendation(
                    id: "viewpoints", title: "Improve viewing angles",
                    action:
                        "Some retained points are seen from similar directions. Open Photo support to inspect suggested side-step viewpoints and capture additional overlapping angles."
                ))
        }
        return items
    }
}
