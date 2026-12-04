import SwiftUI

struct PhotoTrimmingPreview: View {
    let plan: PhotoTrimmingPlan
    let options: PhotoTrimmingOptions
    let projectRoot: String

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text(
                plan.duplicateCount == 0
                    ? "No additional similar photos found."
                    : "Discard \(plan.duplicateCount.formatted()) photos · keep \(plan.enabledAfter.formatted()) enabled"
            )
            .font(.headline)
            if let scale = plan.scale, options.reduceOverlap {
                Text(
                    "Flight span \(scale.flightSpanMetres, specifier: "%.1f") m · GPS \(scale.flightSpanMetres * options.horizontalPercent / 100, specifier: "%.2f") m · altitude \(scale.flightSpanMetres * options.altitudePercent / 100, specifier: "%.2f") m"
                )
                .font(.caption).foregroundStyle(.secondary).help(scale.description)
            }
            if !plan.groups.isEmpty {
                DisclosureGroup("Review proposed groups (\(plan.groups.count))") {
                    LazyVStack(alignment: .leading, spacing: 16) {
                        ForEach(plan.groups) { group in
                            VStack(alignment: .leading, spacing: 6) {
                                Text("Keep \(group.keep.name)").font(.callout.bold())
                                Text("Discard: " + group.duplicates.map(\.name).joined(separator: ", "))
                                    .font(.caption).textSelection(.enabled)
                                HStack {
                                    preview(group.keep)
                                    ForEach(group.duplicates.prefix(3)) { photo in preview(photo) }
                                }
                            }
                        }
                    }.padding(.top, 8)
                }
            }
        }
    }

    private func preview(_ photo: Photo) -> some View {
        DronePhotoThumbnail(
            url: URL(fileURLWithPath: projectRoot).appendingPathComponent(photo.preview), width: 145, height: 110
        )
        .help(photo.name).accessibilityLabel(photo.name)
    }
}
