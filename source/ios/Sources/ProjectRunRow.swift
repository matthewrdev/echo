import EchoMobile
import SwiftUI

struct ProjectRunRow: View {
    let saved: SavedDesktopReview
    var body: some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(saved.title).font(.headline)
            Text("\(saved.review.photos.count) photos · \(saved.review.triangleCount ?? 0) triangles").font(.caption)
            Text(
                "\(saved.savedDate.formatted(date: .abbreviated, time: .shortened)) · Run \(saved.review.runId.prefix(8))"
            )
            .font(.caption).foregroundStyle(.secondary)
            if let settings = saved.review.processingSettings {
                Text(
                    "\(settings.imageDimension) px images · \(settings.depthWidth) px depth · \(settings.textureSize) px texture"
                )
                .font(.caption2).foregroundStyle(.secondary)
            }
        }
    }
}
