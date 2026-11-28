import EchoMobile
import SwiftUI

struct CaptureProjectRow: View {
    let project: CaptureProject
    let latest: SavedDesktopReview?
    var body: some View {
        HStack(spacing: 14) {
            ResultThumbnail(saved: latest)
            VStack(alignment: .leading, spacing: 4) {
                Text(project.name).font(.headline)
                Text(project.created, style: .date).font(.caption).foregroundStyle(.secondary)
                if let latest {
                    Text(latest.customName ?? (latest.isProjectBanner ? "Project banner" : "Latest reconstruction"))
                        .font(.caption2)
                        .foregroundStyle(.secondary)
                    if let count = latest.review.triangleCount, count > 0 {
                        Text("\(count.formatted()) triangles").font(.caption2).foregroundStyle(.secondary)
                    }
                }
            }
        }.padding(.vertical, 4)
    }
}
