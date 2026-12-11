import EchoMobile
import SwiftUI

struct MatchInspectionView: View {
    let preview: URL
    let saved: SavedDesktopReview
    @State private var inspection: MatchInspection?
    @State private var image: UIImage?
    @State private var filter = "All"
    @State private var error: String?

    private var matches: [InspectionMatch] {
        (inspection?.matches ?? []).filter {
            filter == "All" || (filter == "Accepted" && $0.geometricInlier == true)
                || (filter == "Rejected" && $0.geometricInlier == false)
                || (filter == "Unverified" && $0.geometricInlier == nil)
        }
    }
    var body: some View {
        VStack {
            if let inspection, let image {
                Text(name(inspection.a) + " ↔ " + name(inspection.b)).font(.caption).padding(.horizontal)
                Picker("Matches", selection: $filter) {
                    ForEach(["All", "Accepted", "Rejected", "Unverified"], id: \.self) { Text($0) }
                }.pickerStyle(.segmented).padding(.horizontal)
                GeometryReader { geometry in
                    let ratio = Double(inspection.widthA + inspection.widthB) / Double(inspection.height)
                    let width = min(geometry.size.width, geometry.size.height * ratio)
                    let height = width / ratio
                    ZStack {
                        Image(uiImage: image).resizable()
                        Canvas { context, size in
                            for match in matches {
                                var path = Path()
                                path.move(
                                    to: CGPoint(
                                        x: match.a[0] / Double(inspection.widthA + inspection.widthB) * size.width,
                                        y: match.a[1] / Double(inspection.height) * size.height))
                                path.addLine(
                                    to: CGPoint(
                                        x: (Double(inspection.widthA) + match.b[0])
                                            / Double(inspection.widthA + inspection.widthB) * size.width,
                                        y: match.b[1] / Double(inspection.height) * size.height))
                                context.stroke(
                                    path,
                                    with: .color(
                                        match.geometricInlier == true
                                            ? .green : match.geometricInlier == false ? .red : .cyan), lineWidth: 0.7)
                            }
                        }
                    }.frame(width: width, height: height).frame(maxWidth: .infinity, maxHeight: .infinity)
                }
                Text("\(matches.count) shown · \(inspection.total) candidates saved for this pair").font(.caption)
                Text(
                    "Green: geometric inliers · red: geometric outliers · cyan: not verified. Up to 2,000 candidates retained; descriptor rejects are not saved."
                )
                .font(.caption2).foregroundStyle(.secondary).padding()
            } else if let error {
                Text(error).padding()
                PhotoDetailView(url: preview)
            } else {
                ProgressView()
            }
        }.navigationTitle("Photo matches").navigationBarTitleDisplayMode(.inline)
            .task {
                do {
                    let stem = preview.deletingPathExtension()
                    let result = try JSONDecoder().decode(
                        MatchInspection.self, from: Data(contentsOf: stem.appendingPathExtension("json")))
                    try result.validate()
                    guard let bitmap = UIImage(contentsOfFile: stem.appendingPathExtension("base.jpg").path) else {
                        throw MobileError("Pair images unavailable.")
                    }
                    inspection = result
                    image = bitmap
                } catch { self.error = "Interactive matches require a new processing run. Showing the saved preview." }
            }
    }
    private func name(_ id: String) -> String { saved.review.photos.first { $0.id == id }?.name ?? id }
}
